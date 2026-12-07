using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Arterra.Core.Events;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    public class StepBackSetting : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Step Back";
        public EntitySMTasks TaskName = EntitySMTasks.StepBackFromEntity;
        public EntitySMTasks TestProximityState = EntitySMTasks.AttackTarget;
        public EntitySMTasks OnLostTarget = EntitySMTasks.RandomPath;
        public EntitySMTasks OnSteppedBack = EntitySMTasks.ChaseTarget;
        public float BlindDist = 3;
        public int PathDist = 5;
        public object Clone() {
            return new StepBackSetting {
                TestProximityState = TestProximityState,
                OnLostTarget = OnLostTarget,
                OnSteppedBack = OnSteppedBack,
                BlindDist = BlindDist,
                PathDist = PathDist,
                TaskName = TaskName
            };
        }
    }

    public class StepBackBehavior : SpeciesBehavior {
        private StepBackSetting settings;
        private Movement movement;
        private MMove mmove; //optional

        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private Modifier mod;
        private PathFinderBehavior path;

        private float BlindDist => Modifier.Get(mod, MSettings.BlindDist, settings.BlindDist);
        private float WalkSpeed => MMove.Speed(mmove, settings.TaskName, mod, MSettings.WalkSpeed, movement.walkSpeed);

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (manager.TaskIndex != settings.TaskName) return;

            if (!EntityManager.TryGetEntity(manager.TaskTarget, out Entity target)) {
                manager.Transition(settings.OnLostTarget);
                return;
            }

            if (ColliderUpdateBehavior.GetColliderDist(self, target) > BlindDist) {
                manager.Transition(settings.OnSteppedBack);
                return;
            }

            if (!path.pathFinder.hasPath) {
                if (ColliderUpdateBehavior.GetColliderDist(self, target) > BlindDist) {
                    manager.Transition(settings.OnSteppedBack);
                    return;
                }
                
                int PathDist = settings.PathDist;
                int3 pathOrigin = path.GetPathOrigin(settings.TaskName);
                float3 rayDir = math.normalizesafe(pathOrigin - target.position);
                if(!path.FindPathAlongRay(settings.TaskName, pathOrigin, ref rayDir, PathDist + 1,
                    MMove.Profile(mmove, settings.TaskName, self.settings),
                    EntityJob.cxt, out PathFinderBehavior.PathData nPath)
                    || nPath is not { Length: > 0 }) return;
                path.SetPath(pathOrigin, nPath);
            }
            Movement.FollowStatic(self, self.PathCollider, ref path.pathFinder,
                MMove.Profile(mmove, manager.TaskIndex, self.settings),
                WalkSpeed, movement.rotSpeed, self.DeltaTime, GameEvent.Action_Walk,
                MMove.MovementType(mmove, settings.TaskName)
            );
        }

        public bool TransitionToAttack() {
            if (!EntityManager.TryGetEntity(manager.TaskTarget, out Entity target))
                return true;
            if (ColliderUpdateBehavior.GetColliderDist(target, self)  >= BlindDist)
                return true;
            manager.Transition(settings.TaskName);
            return false;
        }

        public void TestAttackAtDistance(object srcId, object tgtId, object cxt) {
            if (tgtId is not Guid TargetId) return;
            if (!EntityManager.TryGetEntity(TargetId, out Entity target)) return;
            if (ColliderUpdateBehavior.GetColliderDist(self, target) >= BlindDist) return;
            (cxt as RefTuple<(float dmg, float3 kb)>).Value.dmg = 0; //no damage if not at attack dist
            if (manager.TaskIndex == settings.TestProximityState) manager.Transition(settings.TaskName);
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Pathfinding, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(StepBackSetting), new StepBackSetting());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }

        
        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalSettings to have StepBackSettings");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out mod)) mod = null;
            manager.RegisterTransition(settings.TestProximityState, TransitionToAttack);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Attack, TestAttackAtDistance);
            this.self = self;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalSettings to have StepBackSettings");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out path))
                throw new System.Exception("Entity: StepBack Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out mod)) mod = null;
            manager.RegisterTransition(settings.TestProximityState, TransitionToAttack);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Attack, TestAttackAtDistance);
            this.self = self;
        }

        public override void Disable(BehaviorEntity.Animal self) {
            self = null;
        }

    }
}