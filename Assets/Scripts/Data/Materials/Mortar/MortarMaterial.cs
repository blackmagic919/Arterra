using Arterra.Core.Network;
using Arterra.Core.Events;
using System;
using Arterra.Data.Entity.Behavior;
using System.Collections;
using Arterra.Core.Storage;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Data.Item;
using Arterra.Utils;
using Arterra.Data.Intrinsic.Mortar;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Editor;
using Arterra.Engine.Audio;
using Arterra.GamePlay;


namespace Arterra.Data.Material
{
    /// <summary> A mortar material which can crush items put into it to produced
    /// crushed variants. </summary>
    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/MortarMat")]
    public class MortarMaterial : SingleLayoutStructureMat {
        /// <summary> The index within the <see cref="MaterialData.Names"> name registry </see> of the 
        /// texture within the texture registry of the icon displayed on the <see cref="PanelNavbarManager">Navbar</see>
        /// referring to the Container.  </summary>
        [RegistryReference("Textures")]
        public int DisplayIcon;
        /// <summary> The maximum amount of  slots this mortar will have for smashing items. Includes both inputs and outputs </summary>
        public int MaxSlotCount;
        /// <summary> The maximum amount of formulas to display in the help menu </summary>
        public int MaxRecipeSlotCount;
        /// <summary>The event that is triggered when this mortar is opened.</summary>
        public Core.Events.GameEvent OpenEvent = Core.Events.GameEvent.Action_OpenMortar;
        [RegistryReference("AudioEvents")]
        public string OpenSound;
        [RegistryReference("AudioEvents")]
        public string CloseSound;
        [RegistryReference("AudioEvents")]
        public string GrindingSound;

        /// <summary>Installs a mortar inventory created using the meta constructor.</summary>
        public override void PrimeGeneratedMeta(in MaterialMetaContext context, ref MapMetadata metadata) {
            if (!TryConsumeGeneratedLayout(ref metadata, out var constructor)) return;
            if (!metadata.TryGet<MortarInventory>(out _))
                metadata = metadata.Set(new MortarInventory(constructor, context.GCoord, MaxSlotCount));
        }


        public override MaterialEditAction OnRemoving(int3 GCoord, Entity.Entity caller, in MapData current, ref MapData desired) {
            if (!current.IsSolid || (desired.SolidDensity >= current.SolidDensity && desired.material == current.material))
                return MaterialEditAction.Allow;
            if (!NetworkManager.IsActingServer || caller == null || !caller.Is(out PlayerInventoriesBehavior player)) return MaterialEditAction.Allow;
            if (!TryGetKeystone(ref GCoord)) return MaterialEditAction.Allow;
            MapData info = CPUMapManager.SampleMap(GCoord);
            if (info.IsNull || !info.IsSolid) return MaterialEditAction.Allow;
            if (!VerifyStructurePlacement(GCoord)) { DropInventoryContent(GCoord); return MaterialEditAction.Allow; }
            if (!CPUMapManager.GetOrCreateMapMeta(GCoord, () => new MortarInventory(GCoord, MaxSlotCount), out var inventory)) return MaterialEditAction.Allow;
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

        private void DropInventoryContent(int3 GCoord) {
            if (!CPUMapManager.TryGetExistingMapMeta(GCoord, out MortarInventory cont))
                return;
            foreach (IItem item in cont.Inventory.Info)
                PlayerInventoriesBehavior.SpawnDrop(item, GCoord);
            CPUMapManager.SetExistingMapMeta<MortarInventory>(GCoord, null);
        }


        public enum InvIndex {
            Input = 0,
            Output = 1,
        }


        // This object will be serialized into the map meta data to store the inventory of the Mortar
        public class MortarInventory : MaterialInventory {
            private static WaitForSeconds _waitForSeconds1_0 = new WaitForSeconds(1.0f);

            //public Inventory inv;
            public StackInventory Inventory;

            [JsonIgnore]
            public GameObject root;


            [JsonIgnore]
            private MortarMaterial settings;
            [JsonIgnore]
            private MortarRecipeSearch RecipeSearch;
            private FMOD.Studio.EventInstance grindingSound;

            [JsonIgnore] protected override Inventory[] Inventories => new Inventory[] { Inventory };
            protected override void InitializeSimulation() {
                Authoring.Is(out PlaceableStructureMat material);
                settings = (MortarMaterial)material;
                if (!NetworkManager.IsActingServer) return;
                Events.AddEventHandler(GameEvent.Apply_MaterialRecipe, Match);
                Events.AddEventHandler(GameEvent.Apply_MaterialGrind, Grind);
            }

            private void Match(object actor, object target, object context) {
                if (!GetPlayer(actor, out var player) || target is not int index) return;
                var recipes = Config.CURRENT.System.MortarFormulas.Reg;
                if ((uint)index >= recipes.Count) return;
                MortarRecipeSearch.MatchRecipe(recipes[index], Inventory, player);
                FlushChanges();
            }

            private void Grind(object actor, object target, object context) {
                if (!GetPlayer(actor, out _) || context is not float elapsed) return;
                TryGrind(elapsed);
                FlushChanges();
            }

            [JsonConstructor]
            public MortarInventory() {
                //Do nothing: this is for newtonsoft deserializer
            }

            internal MortarInventory(int3 GCoord, int MaxSlotCount) : base(GCoord){
                Inventory = new StackInventory(MaxSlotCount);
                position = GCoord;
            }

            public MortarInventory(MaterialData.MetaConstructor constructor, int3 GCoord,  int MaxSlotCount) : base(GCoord){
                Inventory = new StackInventory(constructor, GCoord, MaxSlotCount);
                position = GCoord;
            }

            //Auto Grinding: To Be Added in Future
            public void StartAutoCrushingProcess() {
                return;/* Add once adding ether crystals
                if (MortarFormula.GetMatchingFormula(Inventory, out _) == null)
                    return;
                OctreeTerrain.MainCoroutines.Enqueue(UpdateRoutine());*/
            }

            private IEnumerator UpdateRoutine() {
                while (true) {
                    yield return _waitForSeconds1_0; // Update every second
                    if (!TryGrind(1.0f)) yield break;
                }
            }

            protected override void CreateDisplay() {
                root = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Mortar/Mortar"));
                Transform mortRegion = root.transform.GetChild(0).GetChild(0);
                GameObject center = mortRegion.Find("Input").gameObject;
                RecipeSearch = new MortarRecipeSearch(settings, root.transform, settings.MaxRecipeSlotCount, recipe => RequestRecipe(Config.CURRENT.System.MortarFormulas.Reg.IndexOf(recipe)));

                Animator mortarAnimator = root.GetComponent<Animator>();
                HoldDownUI holdTrigger = mortRegion.Find("Pestle").GetComponent<HoldDownUI>();

                holdTrigger.ClearAllListeners();
                mortarAnimator.SetBool("IsGrinding", false); 
                holdTrigger.AddHeldListener(() => {
                    RequestGrind(Time.deltaTime);
                    if (!grindingSound.isValid())
                        grindingSound = AudioManager.CreateEvent(settings.GrindingSound, (float3)position);
                });
                holdTrigger.AddDownListener(() => {
                   mortarAnimator.SetBool("IsGrinding", true); 
                });
                holdTrigger.AddUpListener(() => {
                   mortarAnimator.SetBool("IsGrinding", false); 
                   AudioManager.StopEvent(grindingSound);
                   grindingSound = default;
                });

                Inventory.InitializeHorizontalDisplay(center, false);
                AudioManager.CreateEvent(settings.OpenSound, (float3)position);

            }

            protected override void ReleaseDisplay() {
                if (root == null) return;
                AudioManager.StopEvent(grindingSound);
                grindingSound = default;
                AudioManager.CreateEvent(settings.CloseSound, (float3)position);
                Inventory.ReleaseStackDisplay();
                RecipeSearch?.Deactivate();
                GameObject.Destroy(root);
                root = null;
            }

            public bool TryGrind(float deltaTime) {
                var formula = MortarFormula.GetMatchingFormula(Inventory, out var inputIndices);
                if (formula == null) return false;

                var items = Config.CURRENT.Generation.Items;
                for (int slot = 0; slot < inputIndices.Length; slot++) {
                    int index = inputIndices[slot];
                    IItem item = items.Retrieve(index).Item;
                    int delta = CustomUtility.GetStaggeredDelta(item.UnitSize * formula.Inputs.value[slot].Rate * deltaTime);
                    Inventory.RemoveStackableKey(index, delta);
                }

                foreach(var output in formula.Outputs.value) {
                    IItem item = Config.CURRENT.Generation.Items.Retrieve(formula.Index(output)).Item;
                    int amount = CustomUtility.GetStaggeredDelta(item.UnitSize * output.Rate * deltaTime);
                    item.Create(formula.Index(output),(int)math.min(amount, item.StackLimit));
                    Inventory.AddStackable(item);
                    //Run out of output space
                    if (item.AmountRaw > 0)
                        return false;
                }
                return true;
            }


            protected override GameEvent OpenEvent => settings.OpenEvent;
            public override Sprite GetNavIcon() => Config.CURRENT.Generation.Textures.Retrieve(
                settings.Names.value[settings.DisplayIcon]).self;
            public override GameObject GetDispContent() => root;

        }
    }

}
