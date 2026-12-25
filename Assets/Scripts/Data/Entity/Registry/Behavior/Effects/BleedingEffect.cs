using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Configuration.Gameplay;
using Arterra.Core.Events;
using Arterra.Editor;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class BleedingEffect : TempBehavior, IEffect {
        public float Strength;
        public float Duration;
        [RegistryReference("Textures")]
        public string EffectIcon;
        [JsonIgnore]public string Icon => EffectIcon;

        private Modifier mod;
        private VitalityBehavior vit;
        
        [JsonProperty] private float progress;
        [JsonProperty] private float accDeltaTime;
        private float _strength => math.max(Modifier.Get(mod, MSettings.Recieve_BleedingStrength, Strength), 0);
        private float _duration => Modifier.Get(mod, MSettings.Recieve_BleedingDuration, Duration);
        public override TempBehavior Create(BehaviorEntity.Animal self = null) {
            if (self == null || !self.Is(out Modifier inflictMod))
                inflictMod = null;
            return new BleedingEffect(){
                Strength = Modifier.Get(inflictMod, MSettings.Recieve_BleedingStrength, Strength),
                Duration = Modifier.Get(inflictMod, MSettings.Recieve_BleedingDuration, Duration),
                EffectIcon = EffectIcon,
            };
        }

        public override bool CanApply(BehaviorEntity.Animal self) {
            return self.Is(out vit);
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!self.Is(out vit))
                throw new System.Exception("Entity: Effector Poison Requires Animal to have Vitality Behavior");
            if (!self.Is(out mod)) mod = null;
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_FlushHealthDelta, OnHealthDelta, EventHandlePriority.OverrideFinal);
            self.Register(this);
            accDeltaTime = 0;
            progress = 0;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) {
            if (!self.Is(out vit))
                throw new System.Exception("Entity: Effector Poison Requires Animal to have Vitality Behavior");
            if (!self.Is(out mod)) mod = null;
            if (self.IsAuthority) self.eventCtrl.AddEventHandler(GameEvent.Entity_FlushHealthDelta, OnHealthDelta, EventHandlePriority.OverrideFinal);
            self.Register(this);
        }

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_FlushHealthDelta, OnHealthDelta);
        }

        private void OnHealthDelta(object source, object target, object context) {
            if (context is RefTuple<float> delta && delta.Value < 0f) accDeltaTime = 0f;
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation) return;
            accDeltaTime += self.DeltaTime;
            progress += self.DeltaTime;

            float damage = accDeltaTime * _strength;
            self.eventCtrl.RaiseEvent(GameEvent.Apply_Damage,
                self.info.rtEntityId, null, (damage, float3.zero));
            if (progress > _duration) self.RemoveBehavior(Id);
        }
    }
}
