using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Arterra.Core.Events;
using Arterra.Data.Entity;
using Arterra.Data.Entity.Behavior;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
public class RideableStateSettings : IBehaviorSetting {
    [JsonIgnore] public static string Name => "Riding State";
    public EntitySMTasks TaskName = EntitySMTasks.FollowRider;
    public EntitySMTasks OnDismount = EntitySMTasks.Idle;
    public float AllowRideAffinity = 5f;

    public object Clone() {
        return new RideableStateSettings {
            TaskName = this.TaskName,
            OnDismount = this.OnDismount, 
            AllowRideAffinity = this.AllowRideAffinity,
        };
    }
}

public class RidableStateBehavior : SpeciesBehavior {
    private RideableStateSettings settings;
    private Movement movement;
    private MMove mmove; //optional
    private float throttle;
    private float steering;

    private RidableBehavior ridable;
    private StateMachineManagerBehavior manager;
    private RelationsBehavior relations;
    private Modifier mod;

    private float AllowRideAffinity => Modifier.Get(mod, MSettings.AllowRideAffinity, settings.AllowRideAffinity);
    private float RunSpeed => MMove.Speed(mmove, settings.TaskName, mod, MSettings.RunSpeed, movement.runSpeed);
    const float AccelTime = 0.075f;

    public void OnDismounted(object src, object caller) {
        if (manager.TaskIndex == EntitySMTasks.FollowRider)
            manager.Transition(settings.OnDismount);
    }

    private void OnGuided(object srcId, object clrId, object cxt) {
        if (clrId is not Guid rider || rider != ridable.RiderTarget ||
            cxt is not RefTuple<(float3 Direction, float Strength, bool IsSteering)> input) return;
        if (input.Value.IsSteering) steering = input.Value.Strength;
        else throttle = input.Value.Strength;
    }

    public override void Update(BehaviorEntity.Animal self) {
        if (self.context is not (BehaviorEntity.UpdateContext.Simulation or BehaviorEntity.UpdateContext.Sync)) return;
        if (HatesMounter()) ridable?.Dismount();
        if (manager.TaskIndex < settings.TaskName)
            manager.Transition(settings.TaskName);
        if (manager.TaskIndex != settings.TaskName) return;
        if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
        
        if (ridable.RiderTarget == Guid.Empty) {
            manager.Transition(settings.OnDismount);
            return;
        }

        float turn = steering;
        float drive = throttle;
        steering = throttle = 0;

        if (turn != 0)
            self.Rotation = Quaternion.AngleAxis(turn * movement.rotSpeed * self.DeltaTime, Vector3.up) * self.Rotation;

        if (drive == 0) return;
        float speed = RunSpeed;
        if (math.length(self.velocity) > speed) return;

        float3 forward = self.Rotation * Vector3.forward;
        if (MMove.MovementType(mmove, settings.TaskName) == Movement.FollowType.Planar) forward.y = 0;
        self.velocity += (speed / AccelTime) * self.DeltaTime * drive * math.normalizesafe(forward);
    }

    private bool HatesMounter() {
        if (ridable.RiderTarget == Guid.Empty) return false;
        return relations.GetAffection(ridable.RiderTarget) < AllowRideAffinity;
    }

    private bool TransitionTo(){
        steering = throttle = 0;
        return ridable.RiderTarget != Guid.Empty;
    }
    private void CanMount(object src, object interactor, object reject) {
        if (reject is not RefTuple<bool> valid) return;
        if (interactor is not Guid riderId) return;
        if (!EntityManager.TryGetEntity(riderId, out Entity rider)) return;
        if (relations != null
            && relations.GetAffection(rider.info.rtEntityId)
            < AllowRideAffinity
        ) {
            valid.Value = false;
            return;   
        }
        
    }

    private void Mounted(object src, object interactor, object context) {
        if (manager.TaskIndex < settings.TaskName)
            manager.Transition(settings.TaskName);
    }

    public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
        heirarchy.TryAdd(Behaviors.StateMachine, heirarchy.Count);
        //Deactivated unless IVitality is implemented
    }

    public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
        heirarchy.TryAdd(typeof(RideableStateSettings), new RideableStateSettings());
        heirarchy.TryAdd(typeof(Movement), new Movement());
    }

    public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
        if (!setting.Is(out settings))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalSettings to have RideableStateSettings");
        if (!setting.Is(out movement))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalSettings to have Movement");
        if (!setting.Is(out mmove)) mmove = null;
        if (!self.Is(out manager))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalInstance to have StateMachineManager");
        if (!self.Is(out ridable))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalInstance to have RideableBehavior");
        if (!self.Is(out relations)) relations = null;
        if (!self.Is(out mod)) mod = null;
        
        manager.RegisterTransition(settings.TaskName, TransitionTo);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Guided, OnGuided);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_CanMount, CanMount);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Action_Mounted, Mounted);
        if (self.IsAuthority) self.eventCtrl.AddContextlessEventHandler(GameEvent.Action_Dismounted, OnDismounted);
    }

    public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord){
        if (!setting.Is(out settings))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalSettings to have RideableStateSettings");
        if (!setting.Is(out movement))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalSettings to have Movement");
        if (!setting.Is(out mmove)) mmove = null;
        if (!self.Is(out manager))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalInstance to have StateMachineManager");
        if (!self.Is(out ridable))
            throw new System.Exception("Entity: RideableState Behavior Requires AnimalInstance to have RideableBehavior");
        if (!self.Is(out relations)) relations = null;
        if (!self.Is(out mod)) mod = null;
        
        manager.RegisterTransition(settings.TaskName, TransitionTo);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_Guided, OnGuided);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_CanMount, CanMount);
        if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Action_Mounted, Mounted);
        if (self.IsAuthority) self.eventCtrl.AddContextlessEventHandler(GameEvent.Action_Dismounted, OnDismounted);
    }

    public override void Disable(BehaviorEntity.Animal self) {
        self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Guided, OnGuided);
    }

}
}
