using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Data.Material;
using Arterra.Editor;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class SourceDamageVulnerabilitySettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Source Damage Vulnerability";

        public Option<List<DamageSource>> Sources;
        private Dictionary<(SourceType, int), DamageSource> sourcesByVariant = new();

        public enum SourceType {
            Material,
            Entity
        }

        [Serializable]
        public struct DamageSource {
            public SourceType Type;
            [RegistryReference("Materials")] public string MaterialName;
            [RegistryReference("Entities")] public string EntityName;
            [Min(0f)] public float DamageMultiplier;
            [Min(0f)] public float KnockbackMultiplier;
        }

        public object Clone() => new SourceDamageVulnerabilitySettings { Sources = Sources };

        public void Preset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            sourcesByVariant = new Dictionary<(SourceType, int), DamageSource>();
            if (Sources.value == null) return;

            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            var entities = Config.CURRENT.Generation.Entities;
            foreach (DamageSource source in Sources.value) {
                switch (source.Type) {
                    case SourceType.Material when !string.IsNullOrEmpty(source.MaterialName)
                        && materials.Contains(source.MaterialName):
                        sourcesByVariant.TryAdd((source.Type, materials.RetrieveIndex(source.MaterialName)), source);
                        break;
                    case SourceType.Entity when !string.IsNullOrEmpty(source.EntityName)
                        && entities.Contains(source.EntityName):
                        sourcesByVariant.TryAdd((source.Type, entities.RetrieveIndex(source.EntityName)), source);
                        break;
                }
            }
        }

        internal bool TryGet((SourceType, int) variant, out DamageSource source) =>
            sourcesByVariant.TryGetValue(variant, out source);
    }

    public class SrcDmgVulnBehavior : SpeciesBehavior {
        private SourceDamageVulnerabilitySettings settings;

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) =>
            hierarchy.TryAdd(Behaviors.Vitality, hierarchy.Count);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(SourceDamageVulnerabilitySettings), new SourceDamageVulnerabilitySettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) =>
            setting.Is(out settings);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            setting.Is(out settings);

        public override void Disable(BehaviorEntity.Animal self) => settings = null;

        internal bool TryScaleDamage(object attacker, ref float damage, ref float3 knockback) {
            if (settings == null) return false;

            (SourceDamageVulnerabilitySettings.SourceType, int) variant;
            switch (attacker) {
                case MaterialDamageSource material:
                    variant = (SourceDamageVulnerabilitySettings.SourceType.Material, material.MaterialIndex);
                    break;
                case Guid id when EntityManager.TryGetEntity(id, out Entity source):
                    variant = (SourceDamageVulnerabilitySettings.SourceType.Entity, (int)source.info.entityType);
                    break;
                default:
                    return false;
            }

            if (!settings.TryGet(variant, out var entry)) return false;
            damage *= entry.DamageMultiplier;
            knockback *= entry.KnockbackMultiplier;
            return true;
        }
    }
}
