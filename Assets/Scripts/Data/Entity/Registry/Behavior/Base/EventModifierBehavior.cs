using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class EventModifierSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Event Modifier";

        public Option<List<Rule>> Rules = new() { value = new() };

        [Serializable]
        public struct Rule {
            public GameEvent Trigger;
            public MSettings Setting;
            public SettingModifier.MType Operation;
            public float Value;
        }

        public object Clone() => new EventModifierSettings { Rules = Rules };
    }

    public class EventModifierBehavior : SpeciesBehavior {
        [JsonProperty] private Dictionary<MSettings, SettingModifier> modifiers = new();
        private readonly List<(GameEvent Event, RefEventHandler Handler)> handlers = new();
        private BehaviorEntity.Animal self;

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) =>
            hierarchy.TryAdd(Behaviors.Modifiers, hierarchy.Count);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(EventModifierSettings), new EventModifierSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out EventModifierSettings settings))
                throw new InvalidOperationException("EventModifierBehavior requires EventModifierSettings.");
            self = owner;
            if (!owner.IsAuthority || settings.Rules.value == null) return;

            foreach (var rule in settings.Rules.value) {
                if (rule.Trigger == GameEvent.None || !math.isfinite(rule.Value)) continue;
                RefEventHandler handler = (_, target, context) => {
                    if (rule.Trigger == GameEvent.Entity_AddModifier && target is MSettings name &&
                        modifiers.TryGetValue(name, out var own) && ReferenceEquals(own, context)) return;

                    EntityManager.AddHandlerEvent(() => {
                        if (self != owner || !owner.active) return;
                        Apply(owner, rule);
                    });
                };
                owner.eventCtrl.AddEventHandler(rule.Trigger, handler);
                handlers.Add((rule.Trigger, handler));
            }
        }

        private void Apply(BehaviorEntity.Animal owner, EventModifierSettings.Rule rule) {
            if (!modifiers.TryGetValue(rule.Setting, out SettingModifier modifier)) {
                modifier = new SettingModifier();
                modifier._Create();
                modifiers.Add(rule.Setting, modifier);
            }
            modifier.type = rule.Operation;
            modifier.value = rule.Value;
            owner.eventCtrl.RaiseEvent(GameEvent.Entity_AddModifier, owner.info.rtEntityId, rule.Setting, modifier);
        }

        public override void Disable(BehaviorEntity.Animal owner) {
            self = null;
            foreach (var (evt, handler) in handlers)
                owner.eventCtrl.RemoveEventHandler(evt, handler);
            handlers.Clear();

            // Keep the modifier IDs when a whole entity is unloaded for saving.
            if (!owner.active || !owner.IsAuthority) return;
            foreach (var pair in modifiers)
                owner.eventCtrl.RaiseEvent(GameEvent.Entity_RemoveModifier, owner.info.rtEntityId, pair.Key, pair.Value.Id);
            modifiers.Clear();
        }
    }
}
