using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class FlapWingsBehaviorSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Flap Wings";

        public Option<List<EntitySMTasks>> FlightStates = new() { value = new() };
        public float MinVerticalSpeed = -1e-4f;

        public object Clone() => MemberwiseClone();
    }

    public class FlapWingsBehavior : SpeciesBehavior {
        private FlapWingsBehaviorSettings settings;
        private StateMachineManagerBehavior state;
        private bool? flapping;

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) =>
            hierarchy.TryAdd(Behaviors.StateMachine, hierarchy.Count);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(FlapWingsBehaviorSettings), new FlapWingsBehaviorSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings) || !self.Is(out state))
                throw new InvalidOperationException("Flap Wings requires settings and State Machine.");
        }

        public override void InitializeVisual(BehaviorEntity.Animal self) => flapping = null;

        public override void Update(BehaviorEntity.Animal self) {
            if (!self.ShouldUpdateAnimations()) return;
            bool flying = settings.FlightStates.value?.Contains(state.TaskIndex) == true;
            bool rising = self.velocity.y >= settings.MinVerticalSpeed;
            bool active = flying && rising;
            if (active == flapping) return;

            flapping = active;
            self.eventCtrl.RaiseEvent(active ? GameEvent.Action_FlapStarted : GameEvent.Action_FlapStopped,
                self.info.rtEntityId, null, null, local: true);
        }

        public override void Disable(BehaviorEntity.Animal self) {
            if (self.active && flapping == true)
                self.eventCtrl.RaiseEvent(GameEvent.Action_FlapStopped, self.info.rtEntityId, null, null, local: true);
            flapping = null;
        }
    }
}
