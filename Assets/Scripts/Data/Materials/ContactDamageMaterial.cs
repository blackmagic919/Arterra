using Arterra.Core.Events;
using Arterra.Core.Storage;
using Arterra.Data.Entity.Behavior;
using Newtonsoft.Json;
using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;

#pragma warning disable CS1591

namespace Arterra.Data.Material {
    public readonly struct MaterialDamageSource {
        public readonly int3 Position;
        public readonly int MaterialIndex;

        [JsonConstructor]
        public MaterialDamageSource(int3 position, int materialIndex) {
            Position = position;
            MaterialIndex = materialIndex;
        }
    }

    [BurstCompile]
    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/ContactDamageMaterial")]
    public class ContactDamageMaterial : MaterialBehavior {
        public float ContactDamage = 0.5f;
        public State state;
        public enum State {
            Solid, Liquid
        }

        public override void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity) {
            if (state == State.Solid) ApplyContactDamage(GCoord, entity);
        }

        public override void OnEntityTouchLiquid(int3 GCoord, Entity.Entity entity) {
            if (state == State.Liquid) ApplyContactDamage(GCoord, entity);
        }

        private void ApplyContactDamage(int3 GCoord, Entity.Entity entity) {
            if (entity == null || !entity.IsAuthority || !entity.Is(out IVitality _)) return;

            MapData sample = CPUMapManager.SampleMap(GCoord);
            if (sample.IsNull) return;
            var source = new MaterialDamageSource(GCoord, sample.material);
            entity.eventCtrl.EnqueueEvent(GameEvent.Apply_Damage,
                entity.info.rtEntityId, source, (ContactDamage, float3.zero));
        }
    }
}

#pragma warning restore CS1591
