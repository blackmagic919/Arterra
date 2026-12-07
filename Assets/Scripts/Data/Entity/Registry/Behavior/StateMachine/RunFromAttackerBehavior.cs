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
        private RunFromPredatorSettings predator; //Optional
        private ChasePreySettings prey; //optional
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
            if (manager.TaskIndex != settings.TaskName) return;
            
            if (!EntityManager.TryGetEntity(manager.TaskTarget, out Entity target))
                manager.TaskTarget = Guid.Empty;
            else if (ColliderUpdateBehavior.GetColliderDist(self, target) > SearchEnemyDist)
                manager.TaskTarget = Guid.Empty;
            if (manager.TaskTarget == Guid.Empty) {
                manager.Transition(settings.OnLostAttacker);
                return;
            }

            if (!path.pathFinder.hasPath) {
                int PathDist = flee.fleeDist;
                float3 rayDir = self.position - target.position;
                int3 pathOrigin = path.GetPathOrigin(settings.TaskName);
                if(!path.FindPathAlongRay(settings.TaskName, pathOrigin, ref rayDir, PathDist + 1,
                    MMove.Profile(mmove, settings.TaskName, self.settings), 
                    EntityJob.cxt, out PathFinderBehavior.PathData nPath)
                    || nPath is not { Length: > 0 }) return;
                path.SetPath(pathOrigin, nPath);
            }
            Movement.FollowStatic(self, self.PathCollider, ref path.pathFinder,
                MMove.Profile(mmove, settings.TaskName, self.settings),
                RunSpeed, movement.rotSpeed, self.DeltaTime, GameEvent.Action_Run,
                MMove.MovementType(mmove, settings.TaskName)
            );
        }

        private void RespondToAttack(object clrId, object atkrId) {
            if (atkrId is not Guid attackerId) return;
            if (!EntityManager.TryGetEntity(attackerId, out Entity attacker)) return;
            if (attacker.info.rtEntityId == self.info.rtEntityId) return;
            if (relations != null && relations.GetAffection(attacker.info.rtEntityId)
                > relations.settings.SuppressInstinctAffection)
                return;
            int entityType = (int)attacker.info.entityType;
            if (predator != null && predator.Recognize(entityType))
                manager.Transition(settings.TaskName);
            else if (prey != null && prey.Recognize(entityType))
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

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out flee))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have Flee");
            if (!setting.Is(out predator)) predator = null;
            if (!setting.Is(out prey)) prey = null;
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            if (self.IsAuthority) self.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_Damaged, RespondToAttack);
            this.self = self;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord){
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out flee))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalSettings to have Flee");
            if (!setting.Is(out predator)) predator = null;
            if (!setting.Is(out prey)) prey = null;
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: RunFromAttacker Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            if (self.IsAuthority) self.eventCtrl.AddContextlessEventHandler(GameEvent.Entity_Damaged, RespondToAttack);
            this.self = self;
        }

        public override void Disable(BehaviorEntity.Animal self) {
            this.self = null;
        }
    }
}