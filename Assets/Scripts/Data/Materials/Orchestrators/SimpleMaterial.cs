using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Material
{

    [CreateAssetMenu(menuName = "Generation/MaterialData/SimpleMaterial")]
    public class SimpleMaterial : MaterialData
    {
        public Option<MaterialBehavior> Logic;
        public MultiLooter looter;
        public override void Preset(MaterialData materialData) {
            DynamicTypes ??= new Dictionary<System.Type, object>();
            if (Logic.value == null) return;
            materialData.Register(Logic.value.GetType(), Logic.value);
            Logic.value.Preset(materialData);
        }

        public override void PropogateMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng) 
            => Logic.value?.PropogateMaterialUpdate(GCoord, ref prng);
        public override void RandomMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng)
            => Logic.value?.RandomMaterialUpdate(GCoord, ref prng);

        public override MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => Logic.value?.OnRemoving(coord, caller, current, ref desired) ?? MaterialEditAction.Allow;

        public override MaterialEditAction OnPlacing(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => Logic.value?.OnPlacing(coord, caller, current, ref desired) ?? MaterialEditAction.Allow;

        public override Item.IItem OnRemoved(int3 coord, in MapData current, in MapData desired) {
            Item.IItem drop = Logic.value?.OnRemoved(coord, current, desired);
            return drop ?? looter.LootItem(new MaterialEdit(coord, current, desired).Removed, Names);
        }

        public override void OnPlaced(int3 coord, in MapData current, in MapData desired)
            => Logic.value?.OnPlaced(coord, current, desired);

        public override void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity) 
            => Logic.value?.OnEntityTouchSolid(GCoord, entity);
        public override void OnEntityTouchLiquid(int3 GCoord, Entity.Entity entity)
            => Logic.value?.OnEntityTouchLiquid(GCoord, entity);

        public override void ConstructMetaData(int3 GCoord, MetaConstructor constructor) {
            base.ConstructMetaData(GCoord, constructor);
            Logic.value?.ConstructMetaData(GCoord, constructor);
        }
    }
}
