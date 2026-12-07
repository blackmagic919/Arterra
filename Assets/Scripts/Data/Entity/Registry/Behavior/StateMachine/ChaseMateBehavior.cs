using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using Newtonsoft.Json;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Editor;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class ChaseMateStateSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Chase Mate";
        public EntitySMTasks Task1Name = EntitySMTasks.ChaseMate;
        public EntitySMTasks Task2Name = EntitySMTasks.Reproduce;
        public EntitySMTasks OnNotFoundTransition = EntitySMTasks.RandomPath;
        public EntitySMTasks OnFinishMateTransition = EntitySMTasks.RandomPath;
        public float MateThreshold;
        public float PregnacyLength;
        public Option<List<EntitySMTasks> > OnSwitchPath;

        public object Clone() {
            return new ChaseMateStateSettings(){
                MateThreshold = MateThreshold,
                Task1Name = Task1Name,
                Task2Name = Task2Name,
                OnNotFoundTransition = OnNotFoundTransition,
                OnFinishMateTransition = OnFinishMateTransition,
                OnSwitchPath = OnSwitchPath,
                PregnacyLength = PregnacyLength
            };
        }

        [Serializable]
        public struct Mate {
            [RegistryReference("Entities")]
            public string MateType;
            [RegistryReference("Entities")]
            public string ChildType;
            public float AmountPerParent;
            public float GeneMutationRate;
        }
    }


    public class ChaseMateBehavior : SpeciesBehavior {
        private ChaseMateStateSettings settings;
        private Movement movement;
        private MMove mmove; //optional

        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private Modifier mod;
        private VitalityBehavior vitality;
        private PathFinderBehavior path;
        private ReproductionBehavior reproduction;
        private RelationsBehavior relations;

        private float MateThreshold => Modifier.Get(mod, MSettings.MateThreshold, settings.MateThreshold);
        private float WalkSpeed(EntitySMTasks taskName) => MMove.Speed(mmove, taskName, mod, MSettings.WalkSpeed, movement.walkSpeed);
        public bool BeginMate() => vitality.healthPercent >= MateThreshold;
        public bool StopMating() => vitality.healthPercent < MateThreshold;

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (manager.TaskIndex == settings.Task1Name)
                ChaseMate();
            else if (manager.TaskIndex == settings.Task2Name)
                Reproduce();
        }
        
        private bool FindMate() {
            if (StopMating()|| !reproduction.settings.FindPreferredMate(self,
                movement.pathDistance, out Entity mate, relations)
            ) {
                return false;
            }
            if (ColliderUpdateBehavior.GetColliderDist(self, mate) < manager.settings.ContactDistance) {
                path.pathFinder.hasPath = false;
                return true;
            }

            int PathDist = movement.pathDistance;
            int3 pathOrigin = path.GetPathOrigin(settings.Task1Name);
            int3 destination = (int3)math.round(mate.origin) - pathOrigin;
            if(!path.FindPathOrApproachTarget(settings.Task1Name, pathOrigin, destination, PathDist + 1,
                MMove.Profile(mmove, settings.Task2Name, self.settings), EntityJob.cxt, out PathFinderBehavior.PathData nPath)
                || nPath is not { Length: > 0 })
                return false;
            path.SetPath(pathOrigin, nPath);
            manager.Transition(settings.Task2Name);
            return true;
        }

        private void ChaseMate() {//I feel you man
            if (!reproduction.settings.FindPreferredMate(self,
                movement.pathDistance, out Entity mate, relations)
            ) {
                manager.Transition(settings.OnNotFoundTransition);
                return;
            }

            Movement.FollowDynamic(self, self.PathCollider, ref path.pathFinder,
                MMove.Profile(mmove, settings.Task1Name, self.settings), mate.origin,
                WalkSpeed(settings.Task1Name), movement.rotSpeed, self.DeltaTime, GameEvent.Action_Walk,
                MMove.MovementType(mmove, settings.Task1Name)
            );
            float mateDist = ColliderUpdateBehavior.GetColliderDist(self, mate);
            if (mateDist < manager.settings.ContactDistance) {
                mate.eventCtrl.RaiseEvent(GameEvent.Apply_EntityMate, mate.info.rtEntityId, self.info.rtEntityId);
                self.eventCtrl.RaiseEvent(GameEvent.Apply_EntityMate, self.info.rtEntityId, mate.info.rtEntityId);
                return;
            }
            if (path.pathFinder.hasPath) return;
            
            if (settings.OnSwitchPath.value != null) {
                foreach(var trans in settings.OnSwitchPath.value) 
                    if (manager.Transition(trans) || manager.TaskIndex != settings.Task1Name) return;
            }

            if (!FindMate()) manager.Transition(settings.OnNotFoundTransition);
        }


        private void Reproduce() {
            if (manager.TaskDuration > 0) return;
            manager.Transition(settings.OnFinishMateTransition);
        } 

        public bool TransitionTo() {
            if (!BeginMate()) return false;
            return FindMate();
        }

        private void TransitionToMate(object srcId, object tgtId, object _) {
            manager.TaskDuration = settings.PregnacyLength;
            manager.Transition(settings.Task2Name);
        }
        private void TestMate(object srcId, object tgtId, object allow) {
            ((RefTuple<bool>)allow).Value &= BeginMate() & (manager.TaskIndex < settings.Task2Name);
        }

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Vitality, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Pathfinding, heirarchy.Count);
            heirarchy.TryAdd(Behaviors.Reproduction, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(ChaseMateStateSettings), new ChaseMateStateSettings());
            heirarchy.TryAdd(typeof(Movement), new Movement());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out reproduction))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have ReproductionBehavior");
            if (!self.Is(out path))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out vitality))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have VitalityBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            manager.RegisterTransition(settings.Task1Name, TransitionTo);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_CanMate, TestMate);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Mate, TransitionToMate);
            this.self = self;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord){
            if (!setting.Is(out settings))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalSettings to have RandomWalkState");
            if (!setting.Is(out movement))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalSettings to have Movement");
            if (!setting.Is(out mmove)) mmove = null;
            if (!self.Is(out manager))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have StateMachineManager");
            if (!self.Is(out reproduction))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have ReproductionBehavior");
            if (!self.Is(out path))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have PathFinderBehavior");
            if (!self.Is(out vitality))
                throw new System.Exception("Entity: ChaseMate Behavior Requires AnimalInstance to have VitalityBehavior");
            if (!self.Is(out relations)) relations = null;
            if (!self.Is(out mod)) mod = null;
            
            manager.RegisterTransition(settings.Task1Name, TransitionTo);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_CanMate, TestMate);
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Mate, TransitionToMate);
            this.self = self;
        }

        public override void Disable(BehaviorEntity.Animal self) {
            this.self = null;
        }
    }
}