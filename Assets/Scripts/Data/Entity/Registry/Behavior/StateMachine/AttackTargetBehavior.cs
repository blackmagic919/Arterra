
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Arterra.Core.Events;
using Arterra.Data.Entity;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class AttackTargetSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Attack Target";
        public EntitySMTasks TaskName = EntitySMTasks.AttackTarget;
        public EntitySMTasks OnTargetPreyDeath = EntitySMTasks.EatEntity;
        public EntitySMTasks OnTargetDeath = EntitySMTasks.Idle;
        public EntitySMTasks OnSeperateTarget = EntitySMTasks.ChaseTarget;
        public EntitySMTasks OnLostTarget = EntitySMTasks.Idle;

        public object Clone() {
            return new AttackTargetSettings(){
                OnTargetPreyDeath = OnTargetPreyDeath,
                OnTargetDeath = OnTargetDeath,
                OnSeperateTarget = OnSeperateTarget,
                OnLostTarget = OnLostTarget,
                TaskName = TaskName
            };
        }
    }

    public class AttackTargetBehavior : SpeciesBehavior {
        private const float ApproachStallTimeout = 0.3f;
        private const float ApproachProgressThreshold = 0.01f;

        private AttackTargetSettings settings;
        private Movement movement;
        private MMove mmove;
        private TargetPolicySettings targets;

        private AttackBehavior attack;
        private StateMachineManagerBehavior manager;
        private Modifier mod;
        private Guid approachTarget;
        private Guid blockedTarget;
        private float bestApproachDistance;
        private float timeWithoutProgress;

        private float AttackDistance => Modifier.Get(mod, MSettings.AttackDistance, attack.settings.AttackDistance);

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (manager.TaskIndex != settings.TaskName) {
                approachTarget = Guid.Empty;
                if (manager.TaskIndex != settings.OnSeperateTarget) blockedTarget = Guid.Empty;
                return;
            }
            blockedTarget = Guid.Empty;
            if (!EntityManager.TryGetEntity(manager.TaskTarget, out Entity target) ||
                !target.Is(out IVitality life)) {
                approachTarget = Guid.Empty;
                manager.TaskTarget = Guid.Empty;
                manager.Transition(settings.OnLostTarget);
                return;
            }

            float distance = ColliderUpdateBehavior.GetColliderDist(self, target);
            float contactDistance = manager.settings.ContactDistance;
            if (life.IsDead) {
                approachTarget = Guid.Empty;
                if (targets?.IsPrey((int)target.info.entityType) == true)
                    manager.Transition(distance <= contactDistance ? settings.OnTargetPreyDeath : settings.OnSeperateTarget);
                else manager.Transition(settings.OnTargetDeath);
                return;
            }

            if (distance > AttackDistance) {
                if (distance <= contactDistance) {
                    if (TryApproach(self, target, distance)) return;
                    blockedTarget = target.info.rtEntityId;
                }
                approachTarget = Guid.Empty;
                manager.Transition(settings.OnSeperateTarget);
                return;
            }

            approachTarget = Guid.Empty;
            float3 atkDir = math.normalizesafe(target.position - self.position); atkDir.y = 0;
            if (Vector3.Magnitude(atkDir) > 1E-05f) self.Rotation = Quaternion.RotateTowards(self.Rotation,
            Quaternion.LookRotation(atkDir), movement.rotSpeed * self.DeltaTime);

            attack.Attack(target);
        }

        private bool CanEnterAttack(BehaviorEntity.Animal self) {
            // Give pathfinding time to reach attack range after a stalled approach.
            if (blockedTarget == Guid.Empty || manager.TaskIndex != settings.OnSeperateTarget ||
                manager.TaskTarget != blockedTarget || !EntityManager.TryGetEntity(blockedTarget, out Entity target) ||
                !target.Is(out IVitality life) || life.IsDead) return true;

            return ColliderUpdateBehavior.GetColliderDist(self, target) <= AttackDistance;
        }

        private bool TryApproach(BehaviorEntity.Animal self, Entity target, float distance) {
            // Measure progress after collision resolution so terrain can send us back to pathfinding.
            if (approachTarget != target.info.rtEntityId || bestApproachDistance - distance >= ApproachProgressThreshold) {
                approachTarget = target.info.rtEntityId;
                bestApproachDistance = distance;
                timeWithoutProgress = 0;
            } else {
                timeWithoutProgress += self.DeltaTime;
                if (timeWithoutProgress >= ApproachStallTimeout) return false;
            }

            float speed = MMove.Speed(mmove, settings.TaskName, mod, MSettings.RunSpeed, movement.runSpeed);
            return Movement.TryFollowDirect(self, self.PathCollider, target.position - self.position, speed,
                movement.rotSpeed, self.DeltaTime, GameEvent.Action_Run, MMove.MovementType(mmove, settings.TaskName));
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Attack, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(AttackTargetSettings), new AttackTargetSettings());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }


        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: AttackTarget Behavior Requires AnimalSettings to have AttackTargetSettings");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: AttackTarget Behavior Requires AnimalSettings to have Movement");
            if (!self.Is(out manager))
                throw new System.Exception("Entity: AttackTarget Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out attack))
                throw new System.Exception("Entity: AttackTarget Behavior Requires AnimalInstance to have AttackBehavior");
            setting.Is(out mmove);
            setting.Is(out targets);
            self.Is(out mod);
            manager.RegisterTransition(settings.TaskName, () => CanEnterAttack(self));
        }

        public override void Disable(BehaviorEntity.Animal self) {
            blockedTarget = Guid.Empty;
        }
    }
}
