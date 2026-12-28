using System;
using System.Collections.Generic;
using Arterra.Core.Events;
using Arterra.Core.Network;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    public interface IBreathState {
        float Remaining { get; }
        float Capacity { get; }
        float Fraction => Capacity > 0 ? Remaining / Capacity : 0;
    }

    [Serializable]
    public class BreathingSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Breathing";
        [UIConditional("RemoteClient:Disable")]
        public float HoldBreathTime;

        public object Clone() => MemberwiseClone();
    }

    public sealed class BreathingBehavior : SpeciesBehavior, IBreathState {
        [JsonProperty] private NetworkVariable<float> breath = new("Breath", NetworkPermission.Server);
        private BehaviorEntity.Animal self;
        private BreathingSettings settings;
        private Modifier mod;
        private bool burrowing;

        public float Remaining => breath.Value;
        public float Capacity => Modifier.Get(mod, MSettings.HoldBreathTime, settings.HoldBreathTime);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(BreathingSettings), new BreathingSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) {
            Bind(self, setting);
            breath.Value = Capacity;
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings)) throw new InvalidOperationException("Breathing requires BreathingSettings.");
            self = owner;
            owner.Is(out mod);
            owner.Register<IBreathState>(this);
            breath.Register(owner);
            if (!owner.IsAuthority) return;

            owner.eventCtrl.AddEventHandler(GameEvent.Entity_InSolid, OnSolid);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_InLiquid, OnLiquid);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_InGas, OnGas);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_Burrow, OnBurrow);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_Unburrow, OnUnburrow);
        }

        private void OnSolid(object source, object target, object context) {
            if (context is not float density) return;
            if (burrowing) HoldBreath(density);
            else MediumExposure.ApplyDamage(self, density);
        }

        private void OnLiquid(object source, object target, object context) {
            if (context is float density) HoldBreath(density);
        }

        private void HoldBreath(float density) {
            breath.Value = math.max(Remaining - self.DeltaTime, 0);
            if (Remaining <= 0) MediumExposure.ApplyDamage(self, density);
        }

        private void OnGas(object source, object target, object context) => breath.Value = Capacity;
        private void OnBurrow(object source, object target, object context) => burrowing = true;
        private void OnUnburrow(object source, object target, object context) => burrowing = false;

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_InSolid, OnSolid);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_InLiquid, OnLiquid);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_InGas, OnGas);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Burrow, OnBurrow);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Unburrow, OnUnburrow);
            self.Unregister(typeof(IBreathState));
            breath.Dispose();
            this.self = null;
        }
    }

    internal static class MediumExposure {
        public static void ApplyDamage(Entity self, float density) {
            if (density <= 0 || (self.Is(out IVitality life) && life.IsDead)) return;
            self.eventCtrl.RaiseEvent(GameEvent.Apply_Damage, self.info.rtEntityId, null, (density / 255f, float3.zero));
        }
    }
}
