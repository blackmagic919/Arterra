using System;
using Arterra.Configuration;
using Arterra.Editor;
using Arterra.Utils;
using Newtonsoft.Json;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public sealed class TargetPolicySettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Target Policy";

        public Option<RangeSet<EntityRule>> Prey;
        public Option<RangeSet<EntityRule>> Predators;

        public bool IsPrey(int type) => TryGetPrey(type, out _);
        public bool IsPredator(int type) => Predators.value?.IsAllowListed(type, out _) == true;

        public bool TryGetPrey(int type, out int preference) {
            preference = default;
            return Prey.value?.IsAllowListed(type, out preference) == true;
        }

        public void Preset(uint type, BehaviorEntity.AnimalSetting setting) {
            var registry = Config.CURRENT.Generation.Entities;
            Prey.value?.Construct(registry);
            Predators.value?.Construct(registry);
        }

        public object Clone() => MemberwiseClone();

        [Serializable]
        public struct EntityRule : IRangeBlock {
            [TagOrRegistryReference("Entities")]
            public TagOrRegistryReference EntityType;
            public IRangeBlock.Policy Policy;

            [JsonIgnore] public TagOrRegistryReference selection {
                readonly get => EntityType;
                set => EntityType = value;
            }

            [JsonIgnore] public IRangeBlock.Policy policy {
                readonly get => Policy;
                set => Policy = value;
            }
        }
    }
}
