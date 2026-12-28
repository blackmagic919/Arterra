using System;
using System.Collections.Generic;
using Arterra.Core.Events;
using Arterra.GamePlay.Interaction;
using Newtonsoft.Json;
using Unity.Mathematics;
using TerrainCollider = Arterra.GamePlay.Interaction.TerrainCollider;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class MapInteractorSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Medium";
        [UIConditional("RemoteClient:Disable")]
        public float Buoyancy;
        [UIConditional("RemoteClient:Disable")]
        public bool FloatWhileAlive = true;
        [UIConditional("RemoteClient:Disable")]
        public bool UseFallDamage = true;

        public object Clone() => MemberwiseClone();
    }

    public class MapInteractBehavior : SpeciesBehavior {
        private const string LiquidGravity = "MapInteractBehavior::Liquid";
        public const float FallDmgThresh = 10;

        private MapInteractorSettings settings;
        private Modifier mod;
        private bool burrowing;

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(MapInteractorSettings), new MapInteractorSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings)) throw new InvalidOperationException("Medium requires MapInteractorSettings.");
            self.Is(out mod);
            if (!self.IsAuthority) return;

            self.eventCtrl.AddEventHandler(GameEvent.Entity_Burrow, OnBurrow);
            self.eventCtrl.AddEventHandler(GameEvent.Entity_Unburrow, OnUnburrow);
            if (settings.UseFallDamage) self.eventCtrl.AddEventHandler(GameEvent.Entity_HitGround, ProcessFallDamage);
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Simulation &&
                self.context != BehaviorEntity.UpdateContext.ClientSimulation) return;

            TerrainInteractor.DetectMapInteraction(self.position,
                OnInSolid: density => Contact(self, GameEvent.Entity_InSolid, density),
                OnInLiquid: density => Contact(self, GameEvent.Entity_InLiquid, density),
                OnInGas: density => Contact(self, GameEvent.Entity_InGas, density));
        }

        private void Contact(BehaviorEntity.Animal self, GameEvent medium, float density) {
            bool simulate = self.context == BehaviorEntity.UpdateContext.Simulation;
            if (simulate && medium != GameEvent.Entity_InLiquid) self.Collider.RemoveGravityState(LiquidGravity);
            self.eventCtrl.RaiseEvent(medium, self.info.rtEntityId, null, density, true);
            if (!simulate || medium != GameEvent.Entity_InLiquid) return;

            bool dead = self.Is(out IVitality life) && life.IsDead;
            if (dead || (settings.FloatWhileAlive && !burrowing)) {
                float buoyancy = Modifier.Get(mod, MSettings.Buoyancy, settings.Buoyancy);
                self.velocity -= self.DeltaTime * buoyancy * EntityJob.cxt.gravity;
            }
            self.Collider.SetGravityState(LiquidGravity, TerrainCollider.GravityPriority.Environment, false);
        }

        private void OnBurrow(object source, object target, object context) => burrowing = true;
        private void OnUnburrow(object source, object target, object context) => burrowing = false;

        private static void ProcessFallDamage(object source, object target, object context) {
            if (context is not (bool gravity, float impact) || !gravity || impact <= FallDmgThresh) return;
            if (source is not Guid id || !EntityManager.TryGetEntity(id, out Entity self)) return;

            double weight = math.max(self.weight, 0) / 25;
            double falloff = (math.exp(weight) - 1) / (math.exp(weight) + 1);
            float damage = (impact - FallDmgThresh) * (float)falloff;
            self.eventCtrl.RaiseEvent(GameEvent.Apply_Damage, id, null, (damage, float3.zero));
        }

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_HitGround, ProcessFallDamage);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Burrow, OnBurrow);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Unburrow, OnUnburrow);
            self.Collider.RemoveGravityState(LiquidGravity);
        }
    }
}
