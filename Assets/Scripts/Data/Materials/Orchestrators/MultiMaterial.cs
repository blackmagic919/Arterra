using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Unity.Mathematics;
using UnityEngine;

#pragma warning disable CS1591

namespace Arterra.Data.Material
{
    public class MaterialBehavior : ScriptableObject, IMaterial {
        /// <summary> Cached Names list from the owning SimpleMaterial, populated during Preset. </summary>
        [SerializeField] protected Option<List<string>> Names;

        public virtual void Preset(MaterialData self) {}

        /// <summary> Returns the registry entry's name of a registry reference coupled with the <see cref="Names">name register</see> </summary>
        /// <param name="index">The index within the <see cref="Names">name register</see> of the name of the reference</param>
        /// <returns>The name of the reference in an external registry or null if a name for <paramref name="index"/> cannot be found. </returns>
        public string RetrieveKey(int index) {
            if (index < 0 || index >= Names.value.Count) return null;
            return Names.value[index];
        }
        public virtual void PropogateMaterialUpdate(int3 GCoord, ref Unity.Mathematics.Random prng){}
        public virtual void RandomMaterialUpdate(int3 GCoord, ref Unity.Mathematics.Random prng){}
        public virtual MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;
        public virtual MaterialEditAction OnPlacing(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired)
            => MaterialEditAction.Allow;
        public virtual Item.IItem OnRemoved(int3 coord, in MapData current, in MapData desired) => null;
        public virtual void OnPlaced(int3 coord, in MapData current, in MapData desired) {}
        public virtual void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity){}
        public virtual void OnEntityTouchLiquid(int3 GCoord, Entity.Entity entity){}
        public virtual object ConstructMetaData(int3 GCoord, MaterialData.MetaConstructor constructor) => null;
    }

    [CreateAssetMenu(menuName = "Generation/MaterialData/MultiMaterial")]
    public class MultiMaterial : MaterialData
    {
        public Registry<MaterialBehavior> Behaviors;
        public MultiLooter looter;

        public override void Preset(MaterialData materialData) {
            DynamicTypes ??= new Dictionary<System.Type, object>();

            Behaviors.Construct();
            foreach (var material in Behaviors.Reg.value) {
                Register(material.Value);
                material.Value.Preset(materialData);
            }
        }

        public override void PropogateMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng = default) {
            foreach (var material in Behaviors.Reg.value)
                material.Value.PropogateMaterialUpdate(GCoord, ref prng);
        }

        public override void RandomMaterialUpdate(int3 GCoord, Unity.Mathematics.Random prng = default) {
            foreach (var material in Behaviors.Reg.value)
                material.Value.RandomMaterialUpdate(GCoord, ref prng);
        }

        public override MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired) {
            foreach (var material in Behaviors.Reg.value) {
                var action = material.Value.OnRemoving(coord, caller, current, ref desired);
                if (action != MaterialEditAction.Allow || desired.data == current.data) return action;
            }
            return MaterialEditAction.Allow;
        }

        public override MaterialEditAction OnPlacing(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired) {
            foreach (var material in Behaviors.Reg.value) {
                var action = material.Value.OnPlacing(coord, caller, current, ref desired);
                if (action != MaterialEditAction.Allow || desired.data == current.data) return action;
            }
            return MaterialEditAction.Allow;
        }

        public override Item.IItem OnRemoved(int3 coord, in MapData current, in MapData desired) {
            foreach (var material in Behaviors.Reg.value) {
                Item.IItem drop = material.Value.OnRemoved(coord, current, desired);
                if (drop != null) return drop;
            }
            return looter.LootItem(new MaterialEdit(coord, current, desired).Removed, Names);
        }

        public override void OnPlaced(int3 coord, in MapData current, in MapData desired) {
            foreach (var material in Behaviors.Reg.value)
                material.Value.OnPlaced(coord, current, desired);
        }

        public override void OnEntityTouchSolid(int3 GCoord, Entity.Entity entity) {
            foreach (var material in Behaviors.Reg.value)
                material.Value.OnEntityTouchSolid(GCoord, entity);
        }

        public override void OnEntityTouchLiquid(int3 GCoord, Entity.Entity entity) {
            foreach (var material in Behaviors.Reg.value)
                material.Value.OnEntityTouchLiquid(GCoord, entity);
        }

        public override object ConstructMetaData(int3 GCoord, MetaConstructor constructor) {
            object result = constructor;
            foreach (var material in Behaviors.Reg.value)
                result = material.Value.ConstructMetaData(GCoord, constructor);
            return result;
        }
    }
}

#pragma warning restore CS1591
