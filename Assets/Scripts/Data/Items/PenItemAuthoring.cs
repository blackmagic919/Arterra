using Arterra.Data.Item;
using Arterra.Core.Events;
using System;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Data.Material;
using Arterra.Core.Storage;
using Arterra.GamePlay;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Data.Entity.Behavior;
using Arterra.Editor;
using Arterra.Engine.Audio;

namespace Arterra.Data.Item
{
    [CreateAssetMenu(menuName = "Generation/Items/Pen")]
    public class PenItemAuthoring : AuthoringTemplate<PenItem>
    {
        public float SelectionRefreshDist;
        public float MaximumSelectionVolume;
        public float MaxDurability = 100;
        [RegistryReference("AudioEvents")]
        public string DragSound;
        [RegistryReference("AudioEvents")]
        public string VolumeLimitSound;
    }

    [Serializable]
    public class PenItem : IItem
    {
        public uint data;
        public float durability;
        private static Catalogue<Authoring> ItemInfo => Config.CURRENT.Generation.Items;
        private static Catalogue<TextureContainer> TextureAtlas => Config.CURRENT.Generation.Textures;
        [JsonIgnore]
        public int TexIndex => TextureAtlas.RetrieveIndex(ItemInfo.Retrieve(Index).TextureName);
        internal PenItemAuthoring settings => ItemInfo.Retrieve(Index) as PenItemAuthoring;
        private InteractionHandler handler;

        [JsonIgnore]
        public int Index
        {
            get => (int)(data >> 16) & 0x7FFF;
            set => data = (data & 0x0000FFFF) | (((uint)value & 0x7FFF) << 16);
        }
        [JsonIgnore]
        public int AmountRaw
        {
            get => (int)(data & 0xFFFF);
            set => data = (data & 0x7FFF0000) | ((uint)value & 0xFFFF);
        }
        public IRegister GetRegistry() => Config.CURRENT.Generation.Items;

        public object Clone() => new PenItem { data = data, durability = durability };
        public void Create(int Index, int AmountRaw)
        {
            this.Index = Index;
            this.AmountRaw = AmountRaw;
            this.durability = settings.MaxDurability;
        }

        public void UpdateEItem(){}
        public void OnEnter(ItemContext cxt) {
            cxt.RegisterEvent(this, GameEvent.Apply_PenAdd,
                (context, bounds) => InteractionHandler.Apply(this, context, bounds, true));
            cxt.RegisterEvent(this, GameEvent.Apply_PenRemove,
                (context, bounds) => InteractionHandler.Apply(this, context, bounds, false));
            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            handler?.Release();
            handler = InteractionHandler.Create(this, cxt);
        }

        public void OnLeave(ItemContext cxt) {
            cxt.UnregisterEvent(GameEvent.Apply_PenAdd);
            cxt.UnregisterEvent(GameEvent.Apply_PenRemove);
            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            handler?.Release();
            handler = null;
        }

        private GameObject display;
        public void AttachDisplay(Transform parent, int itemInd)
        {
            if (display != null)
            {
                display.transform.SetParent(parent, false);
                return;
            }

            display = Indicators.HolderItems.Get();
            display.transform.SetParent(parent, false);
            display.transform.GetComponent<UnityEngine.UI.Image>().sprite = TextureAtlas.Retrieve(ItemInfo.Retrieve(Index).TextureName).self;
            UpdateDisplay();
        }

        public void ClearDisplay(Transform parent)
        {
            if (display == null) return;
            Indicators.HolderItems.Release(display);
            display = null;
        }
        

        internal void UpdateDisplay() {
            if (display == null) return;
            Transform durbBar = display.transform.Find("Bar");
            durbBar.GetComponent<UnityEngine.UI.Image>().fillAmount = durability / settings.MaxDurability;
        }
    }
    class InteractionHandler
    {
        private ItemContext cxt;
        private Bounds SelectBounds; //Inclusive
        private bool hasSelection;
        private PenSelectionIndicator selector;
        private FMOD.Studio.EventInstance dragSound;
        private bool volumeLimitReached;
        private uint SelectedCorner;
        private float3 grabOffset;
        private PenItem item;

        public static Catalogue<Authoring> ItemInfo => Config.CURRENT.Generation.Items;
        public static Catalogue<MaterialData> MatInfo => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        public static InteractionHandler Create(PenItem item, ItemContext cxt)
        {
            InteractionHandler h = new InteractionHandler();
            h.SelectedCorner = 0;
            h.item = item; //Watch out, this can create a circular reference
            h.cxt = cxt;

            
                InputPoller.AddBinding(new ActionBind("Remove", _ => h.RequestEdit(GameEvent.Apply_PenRemove), ActionBind.Exclusion.ExcludeLayer), "ITEM::Pen:RM", "5.0::GamePlay");
                InputPoller.AddBinding(new ActionBind("Place", _ => h.RequestEdit(GameEvent.Apply_PenAdd), ActionBind.Exclusion.ExcludeLayer), "ITEM::Pen:PL", "5.0::GamePlay");
                //When SelectPoint is triggered, DragPoint will also be triggered on the same frame, make sure SelectPoint happens first 
                InputPoller.AddBinding(new ActionBind("PenDraw", h.DragPoint, ActionBind.Exclusion.ExcludeLayer), "ITEM::Pen:DR", "5.0::GamePlay");
                InputPoller.AddBinding(new ActionBind("PenDraw", h.SelectPoint,
                    ActionBind.Exclusion.ExcludeLayer, ActionBind.Policy.Down),
                    "ITEM::Pen:SEL", "5.0::GamePlay");
            
            return h;
        }

        public void Release()
        {
            hasSelection = false;
            AudioManager.StopEvent(dragSound);
            if (selector != null) {
                selector.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(selector.gameObject);
                selector = null;
            }
            item = null;
            
                InputPoller.RemoveBinding("ITEM::Pen:RM", "5.0::GamePlay");
                InputPoller.RemoveBinding("ITEM::Pen:PL", "5.0::GamePlay");
                InputPoller.RemoveBinding("ITEM::Pen:DR", "5.0::GamePlay");
                InputPoller.RemoveBinding("ITEM::Pen:SEL", "5.0::GamePlay");
            
        }

        public void SelectPoint(float _)
        {
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player))
                return;
            Ray cRay = new Ray(player.head, player.Forward);
            if (hasSelection) {
                float crnDist = GetDistClosestCorner(SelectBounds, cRay, out SelectedCorner);
                if (crnDist <= item.settings.SelectionRefreshDist) {
                    BeginDrag(cRay);
                    return;
                }
                hasSelection = false;
                if (selector != null) selector.gameObject.SetActive(false);
            }

            if (!FindNearest(out int3 hitCoord)) return;
            SelectBounds = new Bounds((float3)hitCoord, float3.zero);
            GetDistClosestCorner(SelectBounds, cRay, out SelectedCorner);
            hasSelection = true;
            BeginDrag(cRay);
        }

        private void BeginDrag(Ray ray) {
            volumeLimitReached = false;
            float3 corner = PenSelectionIndicator.GetPreviewCorner(SelectBounds, SelectedCorner);
            // Preserve where the ray grabbed the handle so the selection stays put on press.
            grabOffset = corner - GetProjOntoRay(ray, corner);
            ShowSelection(restartPulse: true);
        }

        public void DragPoint(float _)
        {
            InputPoller.SuspendKeybindPropogation("Remove");
            InputPoller.SuspendKeybindPropogation("Place");
            if (!hasSelection) return;
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player))
                return;
            Ray cRay = new Ray(player.head, player.Forward);
            float3 corner = PenSelectionIndicator.GetPreviewCorner(SelectBounds, SelectedCorner);
            float3 movement = GetProjOntoRay(cRay, corner) + grabOffset - corner;
            uint nextCorner = SelectedCorner;
            Bounds nextBounds = SetCorner(SelectBounds, ref nextCorner, math.round(GetCorner(SelectBounds, SelectedCorner) + movement));
            if (GetVolume(nextBounds.size + Vector3.one) <= item.settings.MaximumSelectionVolume) {
                if (nextBounds != SelectBounds && !dragSound.isValid())
                    dragSound = AudioManager.CreateEvent(item.settings.DragSound, (float3)nextBounds.center);
                volumeLimitReached = false;
                SelectBounds = nextBounds;
                SelectedCorner = nextCorner;
                ShowSelection(restartPulse: false);
            } else if (selector != null) {
                if (!volumeLimitReached) AudioManager.CreateEvent(item.settings.VolumeLimitSound);
                volumeLimitReached = true;
                selector.ShowVolumeLimit();
            }
        }

        private void ShowSelection(bool restartPulse) {
            if (selector == null) selector = PenSelectionIndicator.Create();
            if (selector != null) selector.Show(SelectBounds, SelectedCorner, restartPulse);
        }

        private void RequestEdit(GameEvent type) {
            object bounds = hasSelection ? ((int3)(float3)SelectBounds.min, (int3)(float3)SelectBounds.max) : null;
            cxt.RaiseEvent(type, bounds);
        }

        public static void Apply(PenItem item, ItemContext context, object argument, bool adding) {
            var operation = new InteractionHandler { item = item, cxt = context };
            if (argument != null) {
                if (argument is not ValueTuple<int3, int3> bounds) return;
                float3 size = (float3)bounds.Item2 - bounds.Item1;
                if (math.any(size < 0) || GetVolume(size + 1) > item.settings.MaximumSelectionVolume) return;
                operation.SelectBounds = new Bounds { min = (float3)bounds.Item1, max = (float3)bounds.Item2 };
            }
            float previousDurability = item.durability;
            if (adding) operation.OnTerrainAdd(context, argument != null);
            else operation.OnTerrainRemove(context, argument != null);
            if (item.durability > 0 && item.durability != previousDurability) context.SetDirty();
        }

        public void OnTerrainAdd(ItemContext cxt, bool hasSelection)
        {
            if (!hasSelection)
            {
                if (!FindNearest(out int3 hitCoord)) return;
                if (!FindNextSolidMat(out IItem nextSlot)) return;
                AddNextSolidWithDurability(cxt, hitCoord, nextSlot);
                return;
            }
            int3 GCoord = 0;
            for (GCoord.x = (int)SelectBounds.min.x; GCoord.x <= SelectBounds.max.x; GCoord.x++)
            {
                for (GCoord.y = (int)SelectBounds.min.y; GCoord.y <= SelectBounds.max.y; GCoord.y++)
                {
                    for (GCoord.z = (int)SelectBounds.min.z; GCoord.z <= SelectBounds.max.z; GCoord.z++)
                    {
                        if (item.durability <= 0) return;
                        if (!FindNextSolidMat(out IItem slot)) return;
                        AddNextSolidWithDurability(cxt, GCoord, slot);
                    }
                }
            }
        }


        public void OnTerrainRemove(ItemContext cxt, bool hasSelection)
        {
            if (!hasSelection)
            {
                if (!FindNearest(out int3 hitCoord)) return;
                RemoveSolidWithDurability(cxt, hitCoord);
                return;
            }

            int3 GCoord = 0;
            for (GCoord.x = (int)SelectBounds.min.x; GCoord.x <= SelectBounds.max.x; GCoord.x++)
            {
                for (GCoord.y = (int)SelectBounds.min.y; GCoord.y <= SelectBounds.max.y; GCoord.y++)
                {
                    for (GCoord.z = (int)SelectBounds.min.z; GCoord.z <= SelectBounds.max.z; GCoord.z++)
                    {
                        if (item.durability <= 0) return;
                        RemoveSolidWithDurability(cxt, GCoord);
                    }
                }
            }
        }

        private static float GetVolume(float3 bounds) => bounds.x * bounds.y * bounds.z;
        private static float GetDistFromRay(Ray ray, Vector3 point) => Vector3.Cross(ray.direction, point - ray.origin).magnitude;
        private static float3 GetProjOntoRay(Ray ray, float3 point)
        {
            float3 origin = ray.origin;
            float3 dir = math.normalize(ray.direction); // ensure it's a unit vector
            float3 toPoint = point - origin;
            float t = math.dot(toPoint, dir);
            return origin + t * dir;
        }
        private bool FindNearest(out int3 hitCoord)
        {
            hitCoord = int3.zero;
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return false;
            if (!player.Is(out PlayerInteractionBehavior interact)) return false;
            if (!interact.RayTestSolid(out float3 hitPt)) return false;
            Ray ray = new Ray(player.head, player.Forward);
            int3 hitOrig = (int3)math.floor(hitPt);

            hitCoord = hitOrig;
            for (int i = 0; i < 8; i++)
            {
                int3 hitCorner = hitOrig + new int3(i & 0x1, (i >> 1) & 0x1, (i >> 2) & 0x1);
                float curDist = GetDistFromRay(ray, (float3)hitCorner);
                float bestDist = GetDistFromRay(ray, (float3)hitCoord);
                if (curDist < bestDist) hitCoord = hitCorner;
            }
            return true;
        }

        private static float3 GetCorner(Bounds bounds, uint index)
        {
            float3 min = bounds.min;
            float3 max = bounds.max;
            return new((index & 0x1) == 0 ? min.x : max.x,
                    (index & 0x2) == 0 ? min.y : max.y,
                    (index & 0x4) == 0 ? min.z : max.z);
        }

        private static Bounds SetCorner(Bounds bounds, ref uint index, float3 pos)
        {
            float3 min = bounds.min;
            float3 max = bounds.max;
            // For each axis, if the index bit is 0, that axis corresponds to min; if 1, it’s max
            if ((index & 0x1) == 0) min.x = pos.x; else max.x = pos.x;
            if ((index & 0x2) == 0) min.y = pos.y; else max.y = pos.y;
            if ((index & 0x4) == 0) min.z = pos.z; else max.z = pos.z;
            index ^= ((min.x > max.x) ? 0x1u : 0) | ((min.y > max.y) ? 0x2u : 0) |
            ((min.z > max.z) ? 0x4u : 0);

            // Fix if min > max on any axis (swap if necessary)
            float3 realMin = math.min(min, max);
            float3 realMax = math.max(min, max);

            return new Bounds { min = realMin, max = realMax };
        }

        private static float GetDistClosestCorner(Bounds bounds, Ray ray, out uint CornerIndex)
        {
            CornerIndex = 0;
            float closest = float.PositiveInfinity;
            for (uint i = 0; i < 8; i++)
            {
                float3 corner = PenSelectionIndicator.GetPreviewCorner(bounds, i);
                float dist = GetDistFromRay(ray, corner);
                if (dist > closest) continue;
                CornerIndex = i;
                closest = dist;
            }
            return closest;
        }

        void AddNextSolidWithDurability(ItemContext cxt, int3 hitCoord, IItem AddItem)
        {
            if (item == null) return;
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
            if (!player.Is(out PlayerInteractionBehavior interact)) return;
            
            MapData orig = CPUMapManager.SampleMap(hitCoord);
            ToolTag prop = PlayerInteractionSettings.GetSingleton().DefaultTerraform.value;
            if (!interact.HandleAddSolid(AddItem, hitCoord, prop.TerraformSpeed, out MapData change))
                return;
            int delta = math.abs(change.SolidDensity - orig.SolidDensity);
            item.durability -= prop.ToolDamage * delta;
            item.UpdateDisplay();
            if (item.durability > 0) return;
            cxt.TryRemove();
        }

        void RemoveSolidWithDurability(ItemContext cxt, int3 hitCoord)
        {
            if (item == null) return;
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
            if (!player.Is(out PlayerInteractionBehavior interact)) return;

            MapData orig = CPUMapManager.SampleMap(hitCoord);
            ToolTag prop = PlayerInteractionSettings.GetSingleton().DefaultTerraform.value;
            if (MatInfo.GetMostSpecificTag(TagRegistry.Tags.BareHand, orig.material, out object tag))
                prop = tag as ToolTag;

            MapData prev = orig;
            if (!interact.HandleRemoveSolid(ref orig, hitCoord, prop.TerraformSpeed))
                return;
            
            int delta = math.abs(prev.SolidDensity - orig.SolidDensity);
            item.durability -= prop.ToolDamage * delta;
            item.UpdateDisplay();

            if (item.durability > 0) return;
            cxt.TryRemove();
        }

        private bool FindNextSolidMat(out IItem slotItem)
        {
            int start = cxt.InvId; slotItem = null;
            if (!cxt.TryGetInventory(out Inventory inv))
                return false;
            int capacity = (int)inv.capacity;
            for (int slot = (start + 1) % capacity; slot != start; slot = (slot + 1) % capacity) {
                slotItem = inv.Info[slot];
                if (slotItem == null) continue;
                Authoring authoring = ItemInfo.Retrieve(slotItem.Index);
                if (authoring is not PlaceableItem mSettings) continue;
                if (!mSettings.IsSolid || !MatInfo.Contains(mSettings.MaterialName)) continue;
                return true;
            }
            return false;
        }
    }

}
