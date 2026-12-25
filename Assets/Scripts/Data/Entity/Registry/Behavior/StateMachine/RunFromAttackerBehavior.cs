using System;
using Arterra.Core.Events;
using Newtonsoft.Json;
using Unity.Mathematics;
using System.Collections.Generic;

namespace Arterra.Data.Entity.Behavior {
    public class RunFromAttackerSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Run from Attacker";
        public EntitySMTasks TaskName = EntitySMTasks.RunFromTarget;
        public EntitySMTasks OnLostAttacker = EntitySMTasks.Idle;

        public object Clone() {
            return new RunFromAttackerSettings {
                TaskName = this.TaskName,
                OnLostAttacker = this.OnLostAttacker,
            };
        }
    }

    public class RunFromAttackerBehavior : SpeciesBehavior {
        [JsonIgnore]
        public RunFromAttackerSettings settings;
        private TargetPolicySettings targets;
        private FleeBehaviorSettings flee;
        private EscapeMovement escape;
        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private RelationsBehavior relations;
        private RefEventHandler damageHandler;

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation || manager.TaskIndex != settings.TaskName) return;

            if (!EntityManager.TryGetEntity(manager.TaskTarget, out Entity threat) ||
                ColliderUpdateBehavior.GetColliderDist(self, threat) > escape.SearchDistance) {
                manager.TaskTarget = Guid.Empty;
                manager.Transition(settings.OnLostAttacker);
                return;
            }

            if (escape.HasPath || escape.TryPlan(threat, settings.TaskName))
                escape.Follow(settings.TaskName);
        }

        private void RespondToAttack(object clrId, object atkrId) {
            if (atkrId is not Guid attackerId) return;
            if (!EntityManager.TryGetEntity(attackerId, out Entity attacker)) return;
            if (attacker.info.rtEntityId == self.info.rtEntityId) return;
            if (relations != null && relations.GetAffection(attacker.info.rtEntityId)
                > relations.settings.SuppressInstinctAffection)
                return;
            int entityType = (int)attacker.info.entityType;
            if (targets?.IsPredator(entityType) == true)
                manager.Transition(settings.TaskName);
            else if (targets?.IsPrey(entityType) == true)
                return;
            else if (!flee.FightAggressor)
                manager.Transition(settings.TaskName);
            if (manager.TaskIndex == settings.TaskName)
                manager.TaskTarget = attacker.info.rtEntityId;
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Pathfinding, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(RunFromAttackerSettings), new RunFromAttackerSettings());
            heirarchy.TryAdd(typeof(FleeBehaviorSettings), new FleeBehaviorSettings());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings) || !setting.Is(out flee) || !owner.Is(out manager))
                throw new InvalidOperationException("Run from Attacker requires settings, Flee, and State Machine.");

            self = owner;
            setting.Is(out targets);
            owner.Is(out relations);
            escape = new EscapeMovement(owner, setting);
            if (owner.IsAuthority)
                damageHandler = owner.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_Damaged, RespondToAttack);
        }

        public override void Disable(BehaviorEntity.Animal self) {
            if (damageHandler != null)
                self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Damaged, damageHandler);
            damageHandler = null;
            this.self = null;
        }
    }
}
