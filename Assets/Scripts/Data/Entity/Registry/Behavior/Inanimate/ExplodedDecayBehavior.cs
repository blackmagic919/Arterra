using System;
using System.Collections.Generic;
using Arterra.Core.Events;
using Arterra.Editor;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class ExplodedDecaySettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Exploded Decay";
        [RegistryReference("Entities")]
        public string DropEntity = "EntityItem";

        public object Clone() {
            return new ExplodedDecaySettings {
                DropEntity = DropEntity,
            };
        }
    }

    public class ExplodedDecayBehavior : SpeciesBehavior {
        [JsonIgnore]
        public ExplodedDecaySettings settings;

        private IVitality vitality;
        private bool exploded;

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> heirarchy) {
            heirarchy.TryAdd(Behaviors.Vitality, heirarchy.Count);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> heirarchy) {
            heirarchy.TryAdd(typeof(ExplodedDecaySettings), new ExplodedDecaySettings());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings) || !self.Is(out vitality))
                throw new InvalidOperationException("Exploded Decay requires settings and Vitality.");
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            if (!vitality.IsDead) {
                exploded = false;
                return;
            }
            if (exploded) return;

            exploded = true;
            self.eventCtrl.RaiseEvent(GameEvent.Entity_DropLoot, self.info.rtEntityId, null, settings.DropEntity, local: true);
            EntityManager.ReleaseEntity(self.info.rtEntityId);
        }
    }
}
