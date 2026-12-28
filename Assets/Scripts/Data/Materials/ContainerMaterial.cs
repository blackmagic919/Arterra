using Arterra.Core.Network;
using Arterra.Core.Events;
using System;
using Arterra.Data.Entity.Behavior;
using Arterra.Core.Storage;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Data.Item;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.Editor;
using Arterra.Engine.Audio;
using Arterra.GamePlay.UI;
using Arterra.GamePlay;

namespace Arterra.Data.Material
{
    /// <summary> A container material which can hold items in its meta-data
    /// and is accessible to users who click on the item. </summary>
    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/ContainerMat")]
    public class ContainerMaterial : SingleLayoutStructureMat {
        /// <summary> The index within the <see cref="MaterialData.Names"> name registry </see> of the 
        /// texture within the texture registry of the icon displayed on the <see cref="PanelNavbarManager">Navbar</see>
        /// referring to the Container.  </summary>
        [RegistryReference("Textures")] 
        public int DisplayIcon;
        /// <summary> The maximum amount of item slots this container will have
        /// if it is at maximum density. The actual amount of slots will scale between
        /// one and this depending on how dense the material is.  </summary>
        public int MaxSlotCount;
        /// <summary>The event that is triggered when this chest is opened.</summary>
        public Core.Events.GameEvent OpenEvent = Core.Events.GameEvent.Action_OpenChest;
        [RegistryReference("AudioEvents")]
        public string OpenSound;
        [RegistryReference("AudioEvents")]
        public string CloseSound;

        /// <summary> Even though it does nothing, it needs to fufill the contract so
        /// that it can be used in the same way as other materials. </summary>
        /// <param name="GCoord">The coordinate in grid space of a map entry that is this material</param>
        /// <param name="prng">Optional per-thread pseudo-random seed, to use for randomized behaviors</param>
        public override void RandomMaterialUpdate(int3 GCoord, ref Unity.Mathematics.Random prng) {
            if (!VerifyStructurePlacement(GCoord))
                DropInventoryContent(GCoord);
        }

        /// <summary>Links generated container parts and fills the inventory at the keystone.</summary>
        public override void PrimeGeneratedMeta(in MaterialMetaContext context, ref MapMetadata metadata) {
            if (!TryConsumeGeneratedLayout(ref metadata, out var constructor)) return;
            if (!metadata.TryGet<ContainerInventory>(out _))
                metadata = metadata.Set(new ContainerInventory(constructor, context.GCoord, MaxSlotCount));
        }

        public override MaterialEditAction OnRemoving(int3 GCoord, Entity.Entity caller, in MapData current, ref MapData desired) {
            if (!current.IsSolid || (desired.SolidDensity >= current.SolidDensity && desired.material == current.material))
                return MaterialEditAction.Allow;
            if (!NetworkManager.IsActingServer || caller == null || !caller.Is(out PlayerInventoriesBehavior player)) return MaterialEditAction.Allow;
            if (!TryGetKeystone(ref GCoord)) return MaterialEditAction.Allow;
            MapData info = CPUMapManager.SampleMap(GCoord);
            if (info.IsNull || !info.IsSolid) return MaterialEditAction.Allow;
            if (!VerifyStructurePlacement(GCoord)) { DropInventoryContent(GCoord); return MaterialEditAction.Allow; }
            if (!CPUMapManager.GetOrCreateMapMeta(GCoord, () => new ContainerInventory(GCoord, MaxSlotCount), out var inventory)) return MaterialEditAction.Allow;
            player.OpenMaterial(inventory);
            return MaterialEditAction.Consume;
        }

        public override IItem OnRemoved(int3 GCoord, in MapData current, in MapData desired) {
            if (!current.IsSolid) return null;
            int3 keystone = GCoord;
            if (CPUMapManager.TryGetExistingMapMeta(GCoord, out StructurePartInfo part))
                keystone += part.Delta;
            if (!desired.IsSolid || current.material != desired.material || !VerifyStructurePlacement(GCoord))
                DropInventoryContent(keystone);
            return null;
        }

        public override void OnPlaced(int3 GCoord, in MapData current, in MapData desired) {
            if (!desired.IsSolid) return;
            float progress = (desired.SolidDensity - CPUMapManager.IsoValue) /
                             (255.0f - CPUMapManager.IsoValue);
            int slotCount = Mathf.FloorToInt(MaxSlotCount * progress) + 1;
            if (!CPUMapManager.TryGetExistingMapMeta(GCoord, out ContainerInventory cont)) return;
            if (cont.inv.capacity == slotCount) return;
            cont.inv.ResizeInventory(slotCount, item => PlayerInventoriesBehavior.SpawnDrop(item, GCoord));
            CPUMapManager.MarkMetadataDirty(GCoord);
            cont.PublishAll();
        }

        private void DropInventoryContent(int3 GCoord) {
            if (!CPUMapManager.TryGetExistingMapMeta(GCoord, out ContainerInventory cont))
                return;
            foreach (IItem item in cont.inv.Info)
                PlayerInventoriesBehavior.SpawnDrop(item, GCoord);
            CPUMapManager.SetExistingMapMeta<ContainerInventory>(GCoord, null);
        }
        public class ContainerInventory : MaterialInventory {
            public Inventory inv;
            [JsonIgnore] private ContainerMaterial settings;

            [JsonIgnore] protected override Inventory[] Inventories => new[] { inv };
            protected override void InitializeSimulation() {
                Authoring.Is(out PlaceableStructureMat material);
                settings = (ContainerMaterial)material;
            }

            [JsonConstructor]
            public ContainerInventory() {/*Do nothing: this is for newtonsoft deserializer*/}
            internal ContainerInventory(int3 GCoord, int SlotCount) : base(GCoord) {
                inv = new Inventory(SlotCount);
            }

            internal ContainerInventory(MaterialData.MetaConstructor constructor, int3 GCoord, int SlotCount) : base(GCoord)  {
                inv = new Inventory(constructor, GCoord, SlotCount);
            }

            protected override void CreateDisplay() {
                inv.InitializeDisplay(GameUIManager.UIHandle);
                AudioManager.CreateEvent(settings.OpenSound, (float3)position);
            }

            protected override void ReleaseDisplay() {
                AudioManager.CreateEvent(settings.CloseSound, (float3)position);
                inv.ReleaseDisplay();
            }
            protected override GameEvent OpenEvent => settings.OpenEvent;
            public override Sprite GetNavIcon() => Config.CURRENT.Generation.Textures.Retrieve(
                settings.Names.value[settings.DisplayIcon]).self;
            public override GameObject GetDispContent() => inv.Display?.root;

        }
    }
}
