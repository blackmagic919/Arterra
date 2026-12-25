using System;
using Newtonsoft.Json;
using Unity.Mathematics;
using System.Collections.Generic;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    public class RunFromPredatorSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Run from Predator";
        public EntitySMTasks TaskName = EntitySMTasks.RunFromPredator;
        public EntitySMTasks OverridableStates = EntitySMTasks.AttackTarget;
        public EntitySMTasks OnFinishRunning = EntitySMTasks.Idle;
        public object Clone() => MemberwiseClone();
    }

    public class RunFromPredatorBehavior : SpeciesBehavior {
        [JsonIgnore]
        public RunFromPredatorSettings settings;
        private EscapeMovement escape;
        private TargetPolicySettings targets;
        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private RelationsBehavior relations;

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (manager.TaskIndex <= settings.OverridableStates) {
                DetectPredator();
                return;
            }
            if (manager.TaskIndex != settings.TaskName) return;

            escape.Follow(settings.TaskName);
            if (!escape.HasPath) manager.Transition(settings.OnFinishRunning);
        }

        private void DetectPredator() {
            if (!TryFindPredator(out Entity threat) ||
                !escape.TryPlan(threat, settings.TaskName)) return;

            manager.TaskTarget = threat.info.rtEntityId;
            manager.Transition(settings.TaskName);
        }

        private bool TryFindPredator(out Entity entity) {
            entity = null;
            if (targets?.Predators.value?.AllowList.value is not { Count: > 0 }) return false;

            float sightDist = escape.SearchDistance;
            Entity cEntity = null;
            float closestDist = sightDist + 1;
            Bounds bounds = new(self.position, 2 * new float3(sightDist));
            EntityManager.ESTree.Query(bounds, nEntity => {
                if (nEntity == null) return;
                if (nEntity.info.rtEntityId == self.info.rtEntityId) return;
                if (!targets.IsPredator((int)nEntity.info.entityType)) return;
                if (nEntity.Is(out IVitality vit) && vit.IsDead) return;
                if (relations != null) {
                    float suppressThreshold = relations.settings.SuppressInstinctAffection;
                    if (relations.GetAffection(self.info.rtEntityId) > suppressThreshold) return;
                }

                float dist = ColliderUpdateBehavior.GetColliderDist(self, nEntity);
                if (dist >= closestDist) return;
                cEntity = nEntity;
                closestDist = dist;
            });
            entity = cEntity;
            return entity != null;
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Pathfinding, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(RunFromPredatorSettings), new RunFromPredatorSettings());
            heirarchy.TryAdd(typeof(TargetPolicySettings), new TargetPolicySettings());
            heirarchy.TryAdd(typeof(FleeBehaviorSettings), new FleeBehaviorSettings());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings) || !owner.Is(out manager))
                throw new InvalidOperationException("Run from Predator requires settings and State Machine.");

            self = owner;
            setting.Is(out targets);
            owner.Is(out relations);
            escape = new EscapeMovement(owner, setting);
        }
    }
}
