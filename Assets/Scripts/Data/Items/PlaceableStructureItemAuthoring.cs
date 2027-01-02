using Arterra.Data.Item;
using Arterra.Core.Events;
using System;
using UnityEngine;
using Newtonsoft.Json;
using Unity.Mathematics;
using System.Collections.Generic;
using Arterra.Utils;
using System.Linq;
using Arterra.Core.Storage;
using Arterra.Data.Material;
using Arterra.GamePlay.Interaction;
using Arterra.Configuration;
using Arterra.GamePlay.UI;
using Arterra.Data.Entity.Behavior;
using Arterra.Core;

namespace Arterra.Data.Item {
    public interface IStructurePlacementSnap {
        bool TrySnapPlacement(float3 hitPoint, out int3 keystone, out int3 rotation, out int layout);
    }

    [CreateAssetMenu(menuName = "Generation/Items/StructureItem")]
    public class PlaceableStructureItemAuthoring : PlaceableTemplate<PlaceableStructureItem> {}
    public class PlaceableStructureItem : IItem {
        public uint data;
        private static Catalogue<Authoring> ItemInfo => Config.CURRENT.Generation.Items;
        private static Catalogue<Material.MaterialData> MatInfo => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        private static Catalogue<TextureContainer> TextureAtlas => Config.CURRENT.Generation.Textures;
        private PlaceableStructureItemAuthoring settings => ItemInfo.Retrieve(Index) as PlaceableStructureItemAuthoring;
        private InteractionHandler handler;


        [JsonIgnore]
        public int StackLimit => 0xFFFF;
        [JsonIgnore]
        public int UnitSize => 0xFF;
        [JsonIgnore]
        public int TexIndex => TextureAtlas.RetrieveIndex(ItemInfo.Retrieve(Index).TextureName);

        [JsonIgnore]
        public int Index {
            get => (int)(data >> 16) & 0x7FFF;
            set => data = (data & 0x0000FFFF) | (((uint)value & 0x7FFF) << 16);
        }
        [JsonIgnore]
        public int AmountRaw {
            get => (int)(data & 0xFFFF);
            set {
                data = (data & 0x7FFF0000) | ((uint)value & 0xFFFF);
                UpdateDisplay();
            }
        }
        public IRegister GetRegistry() => Config.CURRENT.Generation.Items;
        public object Clone() => new PlaceableStructureItem { data = data };
        public void Create(int Index, int AmountRaw) {
            this.Index = Index;
            this.AmountRaw = AmountRaw;
        }

        public void OnEnter(ItemContext cxt) {
            cxt.RegisterEvent(this, GameEvent.Apply_PlaceStructure,
                (context, argument) => InteractionHandler.Apply(this, context, argument));
            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            handler?.Release();
            handler = InteractionHandler.Create(this, cxt);
        }
        public void OnLeave(ItemContext cxt) {
            cxt.UnregisterEvent(GameEvent.Apply_PlaceStructure);
            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            handler?.Release();
            handler = null;
        }
        public void UpdateEItem() { }

        private GameObject display;
        public void AttachDisplay(Transform parent, int itemInd) {
            if (display != null) {
                display.transform.SetParent(parent, false);
                return;
            }

            display = Indicators.StackableItems.Get();
            display.transform.SetParent(parent, false);
            display.transform.GetComponent<UnityEngine.UI.Image>().sprite = TextureAtlas.Retrieve(ItemInfo.Retrieve(Index).TextureName).self;
            TMPro.TextMeshProUGUI amount = display.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            amount.text = CustomUtility.FormatAmount((data & 0xFFFF) / (float)UnitSize);
        }

        public void ClearDisplay(Transform parent) {
            if (display == null) return;
            Indicators.StackableItems.Release(display);
            display = null;
        }

        private void UpdateDisplay() {
            if (display == null) return;
            TMPro.TextMeshProUGUI amount = display.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            amount.text = CustomUtility.FormatAmount((data & 0xFFFF) / (float)UnitSize);
        }

        private class InteractionHandler : ArterraRuntime.IUpdateSubscriber{
            private bool active;
            public bool Active {
                get => active;
                set => active = value;
            }
            private ItemContext cxt;
            private PlaceableStructureItem item;
            private RegionReconstructor display;
            private int3 Location;
            private int3 Rotation;
            private int LayoutIndex;
            private bool IsLocked;

            public static InteractionHandler Create(PlaceableStructureItem item, ItemContext cxt) {
                InteractionHandler h = new InteractionHandler();
                h.display = new RegionReconstructor();
                h.IsLocked = false;
                h.Location = 0;
                h.item = item;
                h.cxt = cxt;
                h.active = true;
                ArterraRuntime.MainLoopUpdateTasks.Enqueue(h);
                
                InputPoller.AddBinding(new ActionBind("Place", h.PlaceStructure, ActionBind.Exclusion.ExcludeLayer),
                "ITEM::PlaceableStct:PL", "5.0::GamePlay");
                InputPoller.AddBinding(new ActionBind("Place", (_) => h.IsLocked = false,
                    ActionBind.Exclusion.ExcludeLayer, ActionBind.Policy.Up),
                "ITEM::PlaceableStct:FP", "5.0::GamePlay");            
                return h;
            }
            public void Release() {
                active = false;
                item = null;
                display.Release();
                InputPoller.RemoveBinding("ITEM::PlaceableStct:PL", "5.0::GamePlay");
                InputPoller.RemoveBinding("ITEM::PlaceableStct:FP", "5.0::GamePlay");
                
            }

            public void Update(MonoBehaviour _) {
                if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
                if (!player.Is(out PlayerInteractionBehavior interact)) return;
                if (IsLocked) {
                    display.ReflectMesh(DeserializeStruct(), Location, Rotation);
                    return;
                }

                if (!TrySetTarget(player, interact)) {
                    display.ClearMesh();
                    return;
                }

                display.ReflectMesh(DeserializeStruct(), Location, Rotation);
            }

            private void PlaceStructure(float _) {
                if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
                if (!player.Is(out PlayerInteractionBehavior interact)) return;
                if (!IsLocked) {
                    if (!TrySetTarget(player, interact)) return;
                    IsLocked = true;
                }

                cxt.RaiseEvent(GameEvent.Apply_PlaceStructure, (Location, Rotation, LayoutIndex));
            }

            private bool TrySetTarget(BehaviorEntity.Animal player, PlayerInteractionBehavior interact) {
                if (!interact.RayTestSolid(out float3 hitPt)) return false;
                int material = MatInfo.RetrieveIndex(item.settings.MaterialName);
                if (!MatInfo.Retrieve(material).Is(out PlaceableStructureMat structure)) return false;

                int3 target = default;
                int3 targetRotation = default;
                int targetLayout = 0;
                bool snapped = Terraforming.FindTerraformable(hitPt, PlayerInteractionSettings.GetSingleton().TerraformRadius, coord => {
                    MapData sample = CPUMapManager.SampleMap(coord);
                    if (sample.IsNull || sample.SolidDensity == 0) return false;
                    if (sample.material != material) {
                        if (!CPUMapManager.TryGetExistingMapMeta(coord, out StructureLayoutInfo _)) return false;
                        if (!MatInfo.Retrieve(sample.material).Is(out PlaceableStructureMat member) || member != structure) return false;
                    }

                    int3 keystone = coord;
                    bool hasPart = CPUMapManager.TryGetExistingMapMeta(coord, out StructurePartInfo part);
                    if (hasPart)
                        keystone += part.Delta;

                    PlaceableStructureMat owner = structure;
                    MapData keystoneSample = CPUMapManager.SampleMap(keystone);
                    if (!keystoneSample.IsNull && keystoneSample.SolidDensity > 0
                        && MatInfo.Retrieve(keystoneSample.material).Is(out PlaceableStructureMat keystoneStructure))
                        owner = keystoneStructure;
                    if (owner.VerifyStructurePlacement(coord)) return false;

                    target = keystone;
                    targetRotation = hasPart ? part.Rotation : structure.GetLayout(0).GetRotation(player.head - hitPt);
                    targetLayout = structure.GetPlacedLayout(coord);
                    return true;
                }, out _);

                if (!snapped && structure is IStructurePlacementSnap placementSnap)
                    snapped = placementSnap.TrySnapPlacement(hitPt, out target, out targetRotation, out targetLayout);

                if (!snapped && !TryResolveHitCell(structure, hitPt, player.head, out target, out targetRotation, out targetLayout))
                    return false;

                if (targetLayout < 0 || targetLayout >= structure.LayoutCount) return false;
                var placement = structure.GetLayout(targetLayout);
                int3 origin = placement.GetOrigin(target, targetRotation);
                if (!structure.CanPlaceLayout(origin, targetRotation, targetLayout)) return false;

                Location = origin;
                Rotation = targetRotation;
                LayoutIndex = targetLayout;
                return true;
            }

            private static bool TryResolveHitCell(PlaceableStructureMat structure, float3 hitPt, float3 playerHead,
                out int3 target, out int3 rotation, out int layout) {
                int3 cell = (int3)math.floor(hitPt);
                Span<MapData> samples = stackalloc MapData[8];
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = CPUMapManager.SampleMap(cell + CornerOffset(i));
                int3 supportDirection = GetSupportDirection(samples, hitPt - cell, hitPt - playerHead);
                target = default;
                rotation = default;
                layout = -1;
                bool bestAboveGround = false;
                float bestDistance = float.PositiveInfinity;

                for (int i = 0; i < 8; i++) {
                    int3 corner = cell + CornerOffset(i);
                    MapData sample = samples[i];
                    if (sample.IsNull) continue;

                    bool aboveGround = !sample.IsSolid;
                    float distance = math.lengthsq(hitPt - corner);
                    if (!aboveGround && bestAboveGround) continue;
                    if (aboveGround == bestAboveGround && distance >= bestDistance) continue;
                    if (!structure.TryResolveLayout(corner, playerHead - corner, supportDirection,
                        out int3 candidateRotation, out int candidateLayout))
                        continue;

                    target = corner;
                    rotation = candidateRotation;
                    layout = candidateLayout;
                    bestAboveGround = aboveGround;
                    bestDistance = distance;
                }
                return layout >= 0;
            }

            private static int3 CornerOffset(int index) => new((index >> 2) & 1, (index >> 1) & 1, index & 1);

            private static int3 GetSupportDirection(ReadOnlySpan<MapData> samples, float3 fraction, float3 ray) {
                // The trilinear density gradient points into the support. Use the dominant axis for attachments.
                float4 lowX = new(samples[0].viscosity, samples[1].viscosity, samples[2].viscosity, samples[3].viscosity);
                float4 highX = new(samples[4].viscosity, samples[5].viscosity, samples[6].viscosity, samples[7].viscosity);
                float4 dx = highX - lowX;
                float4 yz = math.lerp(lowX, highX, fraction.x);
                float3 direction = new(
                    math.lerp(math.lerp(dx.x, dx.y, fraction.z), math.lerp(dx.z, dx.w, fraction.z), fraction.y),
                    math.lerp(yz.z - yz.x, yz.w - yz.y, fraction.z),
                    math.lerp(yz.y - yz.x, yz.w - yz.z, fraction.y));
                if (math.all(direction == 0)) direction = ray;
                float3 magnitude = math.abs(direction);
                if (magnitude.y >= magnitude.x && magnitude.y >= magnitude.z) return new int3(0, (int)math.sign(direction.y), 0);
                if (magnitude.x >= magnitude.z) return new int3((int)math.sign(direction.x), 0, 0);
                return new int3(0, 0, (int)math.sign(direction.z));
            }

            public static void Apply(PlaceableStructureItem item, ItemContext context, object argument) {
                if (argument is not ValueTuple<int3, int3, int> placement) return;
                if (!context.TryGetHolder(out BehaviorEntity.Animal player)) return;
                int3 rotation = placement.Item2;
                if (math.any(rotation < 0) || math.any(rotation > 3)) return;
                if (!MatInfo.Retrieve(item.settings.MaterialName).Is(out PlaceableStructureMat structure)) return;
                if (placement.Item3 < 0 || placement.Item3 >= structure.LayoutCount) return;
                if (!structure.CanPlaceLayout(placement.Item1, rotation, placement.Item3)) return;
                var operation = new InteractionHandler { item = item, cxt = context, LayoutIndex = placement.Item3 };
                List<MapPlacement> edit = operation.DeserializeStruct();
                if (edit == null) return;
                if (operation.RemoveConflictMats(player, edit, placement.Item1, rotation)) return;
                operation.PlaceNewMats(player, edit, placement.Item1, rotation);
            }

            private List<MapPlacement> DeserializeStruct() {
                MaterialData placeMat = MatInfo.Retrieve(item.settings.MaterialName);
                if (!placeMat.Is(out PlaceableStructureMat key)) return null;
                return key.GetLayout(LayoutIndex).Structure.value.Select(s => {
                    if (s.map.HasMaterialCheck) s.map.material = (uint)MatInfo.RetrieveIndex(
                        key.RetrieveKey((int)s.map.material));
                    return s;
                }).ToList();
            }

            private delegate bool CheckIterate(MapPlacement check, MapData sample, MapData delta, int3 GCoord);
            private bool RemoveConflictMats(Entity.Entity holder, List<MapPlacement> edit, int3 GCoord, int3 rot) {
                if (!holder.Is(out PlayerInteractionBehavior interact)) return true;
                holder.Is(out PlayerInventoriesBehavior inventories);
                int totalRemAmount = 0;
                int totalSolidAmt = 0;
                IterateStructRemove(edit, GCoord, rot, (_, _, delta, _) => {
                    totalSolidAmt += delta.SolidDensity;
                    totalRemAmount += delta.density;
                    return false;
                });
                if (totalRemAmount == 0) return false;

                var pending = new List<(MaterialEdit Edit, bool GivesItem)>();
                if (!IterateStructRemove(edit, GCoord, rot, (_, current, delta, coord) => {
                    ToolTag tag = PlayerInteractionSettings.GetSingleton().DefaultTerraform.value;
                    if (MatInfo.GetMostSpecificTag(TagRegistry.Tags.BareHand, delta.material, out object prop))
                        tag = (ToolTag)prop;
                    return !Stage(true, delta.SolidDensity) || !Stage(false, delta.LiquidDensity);

                    bool Stage(bool solid, int density) {
                        if (density == 0) return true;
                        float strength = math.sqrt((float)density / totalRemAmount) * tag.TerraformSpeed;
                        var change = new MaterialEdit(coord, current, interact.ProposeRemoval(current, strength, solid));
                        if (!change.Prepare(holder, out var removal, out var placement)) return false;
                        if (removal == MaterialEditAction.ExcludeTarget || placement == MaterialEditAction.ExcludeTarget
                            || !change.HasChanges) return true;
                        bool givesItem = tag.GivesItem && (solid ? change.Current.IsSolid : change.Current.IsLiquid);
                        pending.Add((change, givesItem));
                        current = change.Desired;
                        return true;
                    }
                })) return true;

                foreach (var (change, givesItem) in pending)
                    if (change.Commit(holder, out IItem drop) && givesItem && drop != null)
                        inventories?.AddItem(drop);

                // Liquids can flow back in before placement, so only solid conflicts delay it.
                return totalSolidAmt > 0;
            }

            private bool PlaceNewMats(Entity.Entity holder, List<MapPlacement> edit, int3 GCoord, int3 rot) {
                if (!holder.Is(out PlayerInteractionBehavior interact)
                    || !holder.Is(out PlayerInventoriesBehavior inventories)) return false;
                int totPlaceAmt = 0; int selfPlaceAmt = 0; bool PlaceSelf = true;
                if (!MatInfo.Retrieve(item.settings.MaterialName).Is(out PlaceableStructureMat structure)) return false;
                MapSamplePoint keystone = edit[structure.GetLayout(LayoutIndex).SelfIndex].map;
                int self = (int)keystone.material;
                int3 keystonePosition = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], keystone.Offset);
                if (!IterateStructPlace(edit, GCoord, rot, (c, s, d, gc) => {
                    int placeMaterial = -1;
                    if (!s.IsGaseous) placeMaterial = s.material;
                    if (c.map.HasMaterialCheck) placeMaterial = (int)c.map.material;

                    if (structure.GetPlacementItemMaterial(placeMaterial, LayoutIndex) == self) {
                        selfPlaceAmt += d.density;
                    } else {
                        totPlaceAmt += d.density;
                        if (s.LiquidDensity < c.map.check.bounds.MinLiquid) PlaceSelf = false;
                        if (s.SolidDensity < c.map.check.bounds.MinSolid) PlaceSelf = false;
                    }
                    return false;
                })) return true;

                if (PlaceSelf) totPlaceAmt += selfPlaceAmt;
                if (totPlaceAmt <= 0) return false;

                float placeSpeed = PlayerInteractionSettings.GetSingleton().DefaultTerraform.value.TerraformSpeed;
                var pending = new List<(MaterialEdit Edit, int ItemIndex, bool Solid, MapPlacement Placement)>();
                var budgets = new Dictionary<int, int>();
                int Budget(int index) {
                    if (!budgets.TryGetValue(index, out int available)) {
                        available = PlayerInteractionBehavior.PlacementBudget(inventories, index);
                        budgets[index] = available;
                    }
                    return available;
                }

                if (!IterateStructPlace(edit, GCoord, rot, (placement, current, delta, coord) => {
                    int material = placement.map.HasMaterialCheck ? (int)placement.map.material
                        : current.IsGaseous ? -1 : current.material;
                    if (material == self && !PlaceSelf) return false;
                    int solidItemMaterial = structure.GetPlacementItemMaterial(material, LayoutIndex);
                    return !Stage(PlaceableItem.State.Solid, solidItemMaterial, delta.SolidDensity)
                        || !Stage(PlaceableItem.State.Liquid, material, delta.LiquidDensity);

                    bool Stage(PlaceableItem.State state, int itemMaterial, int density) {
                        if (density == 0 || !FindNextMatIndex(out IItem slot, itemMaterial, state, Budget)) return true;
                        int remaining = Budget(slot.Index);
                        bool solid = state == PlaceableItem.State.Solid;
                        float strength = math.sqrt((float)density / totPlaceAmt) * placeSpeed;
                        MapData desired = solid
                            ? interact.ProposeAddSolid(slot, current, strength, remaining, material)
                            : interact.ProposeAddLiquid(slot, current, strength, remaining);
                        var change = new MaterialEdit(coord, current, desired);
                        if (!change.Prepare(holder, out var removal, out var placing)) return false;
                        if (removal == MaterialEditAction.ExcludeTarget || placing == MaterialEditAction.ExcludeTarget
                            || !PlayerInteractionBehavior.ReservePlacement(change, solid, ref remaining)) return true;
                        budgets[slot.Index] = remaining;
                        pending.Add((change, slot.Index, solid, placement));
                        current = change.Desired;
                        return true;
                    }
                })) return false;

                foreach (var (change, itemIndex, solid, placement) in pending) {
                    if (!interact.CommitPlacement(change, inventories, itemIndex, solid) || !solid) continue;
                    if (change.Desired.material == self || structure.LinksAllMembers)
                        structure.InstallPlacementMetadata(change.Coord, keystonePosition, rot, LayoutIndex);
                    if (placement.modelInfo.Enabled)
                        CPUMapManager.SetExistingMapMeta(change.Coord, placement.modelInfo.Value.Rotate(rot));
                }
                return true;
            }

            private bool IterateStructRemove(List<MapPlacement> edit, int3 GCoord, int3 rot, CheckIterate OnRemove) {
                bool any0 = false;
                for (int i = 0; i < edit.Count; i++) {
                    MapSamplePoint pt = edit[i].map;
                    if (pt.check.OrFlag) { //Only fill first or flag
                        if (any0) continue;
                        else any0 = true;
                    }

                    int3 sCoord = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], pt.Offset);
                    MapData sample = CPUMapManager.SampleMap(sCoord);
                    if (sample.IsNull) continue;
                    MapData remAmount = new MapData { data = 0, material = sample.material };

                    if (pt.HasMaterialCheck && !sample.IsGaseous && pt.material != sample.material) {
                        if (sample.LiquidDensity >= CPUMapManager.IsoValue)
                            remAmount.density = math.max(1, sample.LiquidDensity - (int)CPUMapManager.IsoValue);
                        if (sample.SolidDensity >= CPUMapManager.IsoValue)
                            remAmount.viscosity = math.max(1, sample.SolidDensity - (int)CPUMapManager.IsoValue);
                    }
                    if (pt.check.bounds.MaxSolid < sample.SolidDensity)
                        remAmount.viscosity = math.max(remAmount.viscosity, sample.SolidDensity - (int)pt.check.bounds.MaxSolid);
                    if (pt.check.bounds.MaxLiquid < sample.LiquidDensity)
                        remAmount.density = math.max(remAmount.density, sample.LiquidDensity - (int)pt.check.bounds.MaxLiquid);
                    if (remAmount.density <= 0) continue;
                    if (OnRemove.Invoke(edit[i], sample, remAmount, sCoord)) return false;
                }
                return true;
            }


            private bool IterateStructPlace(List<MapPlacement> edit, int3 GCoord, int3 rot, CheckIterate OnAdd) {
                bool any0 = false;
                for (int i = 0; i < edit.Count; i++) {
                    MapSamplePoint pt = edit[i].map;
                    if (pt.check.OrFlag) { //Only fill first or flag
                        if (any0) continue;
                        else any0 = true;
                    }

                    int3 sCoord = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], pt.Offset);
                    MapData sample = CPUMapManager.SampleMap(sCoord);
                    if (sample.IsNull) continue;
                    MapData addAmt = new MapData { data = 0, material = sample.material };
                    if (pt.HasMaterialCheck && !sample.IsGaseous && pt.material != sample.material)
                        continue;

                    uint targetLiquid = pt.check.bounds.MinLiquid;
                    uint targetSolid = pt.check.bounds.MinSolid + (pt.check.bounds.MaxSolid - pt.check.bounds.MinSolid) / 2;
                    if (targetLiquid > sample.LiquidDensity)
                        addAmt.density = (int)targetLiquid - sample.LiquidDensity;
                    if (targetSolid > sample.SolidDensity)
                        addAmt.viscosity = (int)targetSolid - sample.SolidDensity;
                    if (addAmt.density == 0) continue;
                    if (OnAdd.Invoke(edit[i], sample, addAmt, sCoord)) return false;
                }
                return true;
            }

            private bool FindNextMatIndex(out IItem slotItem, int matIndex, PlaceableItem.State state, Func<int, int> budget) {
                int start = cxt.InvId;
                slotItem = null;

                if (!cxt.TryGetInventory(out Inventory inv))
                    return false;

                int capacity = (int)inv.capacity;
                int slot = start % capacity;

                do {
                    slotItem = inv.Info[slot];
                    if (slotItem != null && budget(slotItem.Index) > 0) {
                        Authoring authoring = ItemInfo.Retrieve(slotItem.Index);
                        if (authoring is PlaceableItem mSettings) {
                            if ((matIndex == -1 || MatInfo.RetrieveIndex(mSettings.MaterialName) == matIndex) &&
                                mSettings.MaterialState == state) {
                                return true;
                            }
                        }
                    }
                    slot = (slot + 1) % capacity;
                } while (slot != start);

                return false;
            }
        }
    }
}
