using Arterra.Core.Events;
using Arterra.Utils;
using System;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Data.Material;
using Arterra.Core.Storage;
using Arterra.GamePlay;
using static Arterra.Data.Entity.Behavior.PlayerInteractionBehavior;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Data.Entity.Behavior;

namespace Arterra.Data.Item
{
    //This type inherits ToolItemAuthoring which inherits AuthoringTemplate<ToolItem>  which
    //inherits Authoring which inherits Category<Authoring>
    [CreateAssetMenu(menuName = "Generation/Items/MatConverter")]
    public class MatConverterAuthoring : PlaceableTemplate<MatConverterItem>{
        /// <summary> The radius, in grid space, of the spherical region around the user's
        /// cursor that will be modified when the user terraforms the terrain. </summary>
        public int TerraformRadius = 1;
        /// <summary> The tag used to determine what a material is converted to and how 
        /// to convert it. </summary>
        public TagRegistry.Tags ConverterTag;
    }

    [Serializable]
    public class MatConverterItem : IItem {
        public uint data;
        protected static Catalogue<Authoring> ItemInfo => Config.CURRENT.Generation.Items;
        protected static Catalogue<MaterialData> MatInfo => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        private static Catalogue<TextureContainer> TextureAtlas => Config.CURRENT.Generation.Textures;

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
        public virtual object Clone() => new MatConverterItem { data = data };
        public void Create(int Index, int AmountRaw) {
            this.Index = Index;
            this.AmountRaw = AmountRaw;
        }
        public void UpdateEItem() { }

        public virtual void OnEnter(ItemContext cxt) {
            cxt.RegisterEvent(this, GameEvent.Apply_ConvertMaterial, PlayerModifyTerrain);

            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            
                InputPoller.AddBinding(new ActionBind(
                    "ConvertMaterial",
                    _ => RequestModifyTerrain(cxt),
                    ActionBind.Exclusion.None
                ), "ITEM::MatConverter:CNV", "5.0::GamePlay");
            
        }

        public virtual void OnLeave(ItemContext cxt) {
            cxt.UnregisterEvent(GameEvent.Apply_ConvertMaterial);

            if (!cxt.IsOwner || cxt.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            
                InputPoller.RemoveBinding("ITEM::MatConverter:CNV", "5.0::GamePlay");
            
        }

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

        private MatConverterAuthoring settings => ItemInfo.Retrieve(Index) as MatConverterAuthoring;

        private void RequestModifyTerrain(ItemContext cxt) {
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player) || !player.Is(out PlayerInteractionBehavior interact)) return;
            if (!interact.RayTestSolid(out float3 hitPt)) return;
            if (EntityManager.ESTree.FindClosestAlongRay(player.head, hitPt, player.info.rtEntityId, out _, out _)) return;
            if (settings.MaterialName == null) return;
            bool CanConvert(int3 GCoord) {
                MapData map = CPUMapManager.SampleMap(GCoord);
                return map.material == MatInfo.RetrieveIndex(settings.MaterialName) || IMaterialConverting.CanConvert(map, GCoord, settings.ConverterTag, out ConvertibleToolTag _);
            }
            if (!Terraforming.FindTerraformable(hitPt, settings.TerraformRadius, CanConvert, out _)) return;
            InputPoller.SuspendKeybindPropogation("ConvertMaterial", ActionBind.Exclusion.ExcludeLayer);
            cxt.RaiseEvent(GameEvent.Apply_ConvertMaterial);
        }

        private void PlayerModifyTerrain(ItemContext cxt) {
            if (!cxt.TryGetHolder(out BehaviorEntity.Animal player)) return;
            if (!player.Is(out PlayerInteractionBehavior interact)) return;
            if (!interact.RayTestSolid(out float3 hitPt)) return;
            if (EntityManager.ESTree.FindClosestAlongRay(player.head, hitPt, player.info.rtEntityId, out _, out _))
                return;
            if (settings.MaterialName == null) {
                Debug.LogError("MaterialName is not set for MatConverterItem at index " + Index);
                return;
            }

            //Exclude only on hit (consume keybind only when pointing at ground)

            int curMat = MatInfo.RetrieveIndex(settings.MaterialName);
            MapData Propose(int3 coord, float _, MapData current) {
                if (current.material == curMat ||
                    !IMaterialConverting.CanConvert(current, coord, settings.ConverterTag, out ConvertibleToolTag tag)
                    || UnityEngine.Random.Range(0f, 1f) > tag.TerraformSpeed) return current;
                MapData desired = current;
                desired.material = curMat;
                return desired;
            }

            void Commit(MaterialEdit edit) {
                if (AmountRaw == 0 ||
                    !IMaterialConverting.CanConvert(edit.Current, edit.Coord, settings.ConverterTag, out ConvertibleToolTag tag)
                    || !edit.Commit(null, out IItem drop)) return;
                if (tag.GivesItem) PlayerInventoriesBehavior.SpawnDrop(drop, edit.Coord);
                AmountRaw -= CustomUtility.GetStaggeredDelta(AmountRaw,
                    -tag.ToolDamage * edit.Current.density, StackLimit);
            }
            
            var previousValue = AmountRaw;
            Terraforming.Terraform(hitPt, settings.TerraformRadius, player, Propose, Commit);
            UpdateDisplay();
            
            if (AmountRaw > 0) {
                if (AmountRaw != previousValue)
                    cxt.SetDirty();
                return;
            }
            //Removes itself
            cxt.TryRemove();
        }
    }
}
