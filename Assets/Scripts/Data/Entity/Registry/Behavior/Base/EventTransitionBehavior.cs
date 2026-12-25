using System;
using System.Collections.Generic;
using System.Linq;
using Arterra.Configuration;
using Arterra.Core.Events;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class EventTransitionSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Event Transition";

        public Option<List<Rule>> Rules = new() { value = new() };

        [Serializable]
        public struct Rule {
            public GameEvent Trigger;
            public Optional<EntitySMTasks> From;
            public EntitySMTasks To;
        }

        public object Clone() => new EventTransitionSettings { Rules = Rules };
    }

    public class EventTransitionBehavior : SpeciesBehavior {
        private readonly List<(GameEvent Event, RefEventHandler Handler)> handlers = new();
        private BehaviorEntity.Animal self;

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) =>
            hierarchy.TryAdd(Behaviors.StateMachine, hierarchy.Count);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(EventTransitionSettings), new EventTransitionSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out EventTransitionSettings settings))
                throw new InvalidOperationException("EventTransitionBehavior requires EventTransitionSettings.");
            if (!owner.Is(out StateMachineManagerBehavior manager))
                throw new InvalidOperationException("EventTransitionBehavior requires StateMachineManagerBehavior.");
            self = owner;
            if (!owner.IsAuthority || settings.Rules.value == null) return;

            foreach (var rules in settings.Rules.value.GroupBy(rule => rule.Trigger)) {
                if (rules.Key == GameEvent.None) continue;
                RefEventHandler handler = (_, _, _) => {
                    EntityManager.AddHandlerEvent(() => {
                        if (self != owner || !owner.active || !owner.IsAuthority) return;
                        foreach (var rule in rules) {
                            if (rule.From.Enabled && rule.From.Value != manager.TaskIndex) continue;
                            if (manager.Transition(rule.To)) return;
                        }
                    });
                };
                owner.eventCtrl.AddEventHandler(rules.Key, handler);
                handlers.Add((rules.Key, handler));
            }
        }

        public override void Disable(BehaviorEntity.Animal owner) {
            self = null;
            foreach (var (evt, handler) in handlers)
                owner.eventCtrl.RemoveEventHandler(evt, handler);
            handlers.Clear();
        }
    }
}
