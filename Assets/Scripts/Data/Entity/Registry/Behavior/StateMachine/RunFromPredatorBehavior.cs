using System;
using Arterra.Data.Entity;
using Arterra.Core.Events;
using Newtonsoft.Json;
using Unity.Mathematics;
using Arterra.Configuration;
using System.Collections.Generic;
using UnityEngine;
using Arterra.Utils;

namespace Arterra.Data.Entity.Behavior {
    public class RunFromPredatorSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Run from Predator";
        public EntitySMTasks TaskName = EntitySMTasks.RunFromPredator;
        public EntitySMTasks OverridableStates = EntitySMTasks.AttackTarget;
        public EntitySMTasks OnFinishRunning = EntitySMTasks.Idle;
        public Option<RangeSet<ChasePreySettings.EntityWrapper>> Predators;
        public static bool HasPredators(RunFromPredatorSettings val) => !(val == null 
        || val.Predators.value == null || val.Predators.value.AllowList.value == null
        || val.Predators.value.AllowList.value == null || val.Predators.value.AllowList.value.Count == 0);


        public object Clone() {
            return new RunFromPredatorSettings {
                TaskName = this.TaskName,
                OverridableStates = this.OverridableStates,
                OnFinishRunning = this.OnFinishRunning,
                Predators = this.Predators
            };
        }

        public void Preset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            Catalogue<Authoring> eReg = Config.CURRENT.Generation.Entities;
            if (Predators.value == null) return;
            Predators.value.Construct(eReg);
        }

        public bool FindClosestPredator(Entity self, float sightDist, out Entity entity, RelationsBehavior relations = null) {
            entity = null; 
            if (!HasPredators(this)) return false;

            Entity cEntity = null; float closestDist = sightDist + 1;
            Bounds bounds = new(self.position, 2 * new float3(sightDist));
            EntityManager.ESTree.Query(bounds, nEntity => {
                if (nEntity == null) return;
                if (nEntity.info.rtEntityId == self.info.rtEntityId) return;
                if (!Predators.value.IsAllowListed((int)nEntity.info.entityType, out _)) return;
                if (nEntity.Is(out VitalityBehavior vit) && vit.IsDead) return;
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

        public bool Recognize(int index) => Predators.value.IsAllowListed(index, out _);
    }

    public class RunFromPredatorBehavior : SpeciesBehavior {
        [JsonIgnore]
        public RunFromPredatorSettings settings;
        private FleeBehaviorSettings flee;
        private Movement movement;
        private MMove mmove; //optional

        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private PathFinderBehavior path;
        private RelationsBehavior relations;
        private Modifier mod;

        private float SearchEnemyDist => Modifier.Get(mod, MSettings.SearchEnemyDist, flee.detectDist);
        private float RunSpeed => MMove.Speed(mmove, settings.TaskName, mod, MSettings.RunSpeed, movement.runSpeed);

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (manager.TaskIndex <= settings.OverridableStates) {
                DetectPredator();
                return;
            } else if (manager.TaskIndex != settings.TaskName) return;

            Movement.FollowStatic(self, self.PathCollider, ref path.pathFinder,
                MMove.Profile(mmove, settings.TaskName, self.settings),
                RunSpeed, movement.rotSpeed, self.DeltaTime, GameEvent.Action_Run,
                MMove.MovementType(mmove, settings.TaskName)
            );
            if (!path.pathFinder.hasPath) {
                manager.Transition(settings.OnFinishRunning);
                return;
            }
        }

        private void DetectPredator() {
            if (!settings.FindClosestPredator(self, SearchEnemyDist, out Entity predator, relations))
                return;

            int PathDist = flee.fleeDist;
            float3 rayDir = self.position - predator.position;
            int3 pathOrigin = path.GetPathOrigin(settings.TaskName);
            if(!path.FindPathAlongRay(settings.TaskName, pathOrigin, ref rayDir, PathDist + 1,
                MMove.Profile(mmove, settings.TaskName, self.settings), EntityJob.cxt, out PathFinderBehavior.PathData nPath)
                || nPath is not { Length: > 0 })
                return;
            path.SetPath(pathOrigin, nPath);
            manager.TaskTarget = predator.info.rtEntityId;
            manager.Transition(settings.TaskName);
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Pathfinding, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(RunFromPredatorSettings), new RunFromPredatorSettings());
            heirarchy.TryAdd(typeof(FleeBehaviorSettings), new FleeBehaviorSettings());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!setting.Is(out flee))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have Flee");
            if (!self.Is(out manager))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            this.self = self;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord){
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!setting.Is(out flee))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalSettings to have Flee");
            if (!self.Is(out manager))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: RunFromPredator Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            this.self = self;
        }

        public override void Disable(BehaviorEntity.Animal self) {
            this.self = null;
        }
    }
}