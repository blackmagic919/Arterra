using Arterra.Core.Network;
using Arterra.Core.Events;
using System;
using Arterra.Data.Entity.Behavior;
using System.Collections;
using Arterra.Core.Storage;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Arterra.Data.Intrinsic.Furnace;
using Arterra.Data.Item;
using Arterra.Editor;
using Arterra.Engine.Audio;
using Arterra.Configuration;
using Arterra.Utils;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.GamePlay;
using Arterra.Core;

namespace Arterra.Data.Material
{
    /// <summary> A furnace material which can hold fuel items, input items and output items in its meta-data
    /// and is accessible to users who click on the item. 
    /// A furnace is a type of container that can burn fuel items to smelt items and store the resulting output items. </summary>
    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/FurnaceMat")]
    public class FurnaceMaterial : SingleLayoutStructureMat {
        /// <summary> The index within the <see cref="MaterialData.Names"> name registry </see> of the 
        /// texture within the texture registry of the icon displayed on the <see cref="PanelNavbarManager">Navbar</see>
        /// referring to the Container.  </summary>
        [RegistryReference("Textures")]
        public int DisplayIcon;
        /// <summary> The tag that must be present on the material for furnace to use it as fuel.  
        /// The object associated with this tag in <see cref="TagRegistry"/> must be of type <see cref="ConvertableTag"/> </summary>
        public TagRegistry.Tags FuelTag;
        /// <summary> The name of the material that will be swapped with the current material
        /// when the furnace enters a "lit" state, this new material can be used to give a glowing effect  </summary>
        [RegistryReference("Materials")]
        public string LitFurnaceMaterial;
        /// <summary> The name of the material that will be swapped with the current material
        /// when the furnace enters an "unlit" state, this should generally be the base material  </summary>
        [RegistryReference("Materials")]
        public string UnlitFurnaceMaterial;
        /// <summary> The maximum amount of item slots this furnace will have for Input items </summary>
        public int MaxInputSlotCount;
        /// <summary> The maximum amount of item slots this furnace will have for Output items </summary>
        public int MaxOutputSlotCount;
        /// <summary> The maximum amount of item slots this furnace will have for Fuel items </summary>
        public int MaxFuelSlotCount;
        /// <summary> The maximum amount of formulas to display in the help menu </summary>
        public int MaxRecipeSlotCount;
        /// <summary>The event that is triggered when this furnace is opened.</summary>
        public Core.Events.GameEvent OpenEvent = Core.Events.GameEvent.Action_OpenFurnace;
        [RegistryReference("AudioEvents")]
        public string OpenSound;
        [RegistryReference("AudioEvents")]
        public string CloseSound;
        [RegistryReference("AudioEvents")]
        public string CracklingSound;


        /// <summary>Installs a furnace inventory created using the meta constructor.</summary>
        public override void PrimeGeneratedMeta(in MaterialMetaContext context, ref MapMetadata metadata) {
            if (TryConsumeGeneratedLayout(ref metadata, out var constructor) && !metadata.TryGet<FurnaceInventory>(out _))
                metadata = metadata.Set(new FurnaceInventory(constructor, context.GCoord, MaxInputSlotCount, MaxOutputSlotCount, MaxFuelSlotCount));

            if (ArterraRuntime.instance == null || !context.VoxelData.IsSolid || string.IsNullOrEmpty(CracklingSound)
                || !metadata.TryGet<FurnaceInventory>(out _)) return;
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            if (materials.RetrieveName(context.VoxelData.material) == LitFurnaceMaterial)
                metadata = metadata.TrackResource(new CracklingPlayback(CracklingSound, (float3)context.GCoord));
        }

        private sealed class CracklingPlayback : IDisposable {
            private FMOD.Studio.EventInstance sound;
            private bool active = true;

            public CracklingPlayback(string soundName, float3 position) {
                ArterraRuntime.MainCoroutines.Enqueue(Play());

                IEnumerator Play() {
                    var interval = new WaitForSeconds(0.2f);
                    while (active) {
                        if (!sound.isValid()) sound = AudioManager.CreateEvent(soundName, position);
                        yield return interval;
                    }
                }
            }

            public void Dispose() {
                active = false;
                AudioManager.StopEvent(sound);
            }
        }

        public override MaterialEditAction OnRemoving(int3 GCoord, Entity.Entity caller, in MapData current, ref MapData desired) {
            if (!current.IsSolid || (desired.SolidDensity >= current.SolidDensity && desired.material == current.material))
                return MaterialEditAction.Allow;
            if (!NetworkManager.IsActingServer || caller == null || !caller.Is(out PlayerInventoriesBehavior player))
                return MaterialEditAction.Allow;
            if (!TryGetKeystone(ref GCoord)) return MaterialEditAction.Allow;

            MapData info = CPUMapManager.SampleMap(GCoord);
            if (info.IsNull || !info.IsSolid) return MaterialEditAction.Allow;
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            if (!materials.Retrieve(info.material).Is(out FurnaceMaterial furnace)) return MaterialEditAction.Allow;
            return furnace.OpenInventory(GCoord, player) ? MaterialEditAction.Consume : MaterialEditAction.Allow;
        }

        private bool OpenInventory(int3 GCoord, PlayerInventoriesBehavior player) {
            if (!VerifyStructurePlacement(GCoord)) { DropInventoryContent(GCoord); return false; }
            if (!CPUMapManager.GetOrCreateMapMeta(GCoord, () => new FurnaceInventory(GCoord, MaxInputSlotCount, MaxOutputSlotCount, MaxFuelSlotCount), out var inventory)) return false;
            player.OpenMaterial(inventory);
            return true;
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
            if (!CPUMapManager.TryGetExistingMapMeta(GCoord, out FurnaceInventory cont))
                return;
            foreach (IItem item in cont.FuelInventory.Info)
                PlayerInventoriesBehavior.SpawnDrop(item, GCoord);
            foreach (IItem item in cont.InputInventory.Info)
                PlayerInventoriesBehavior.SpawnDrop(item, GCoord);
            foreach (IItem item in cont.OutputInventory.Info)
                PlayerInventoriesBehavior.SpawnDrop(item, GCoord);
            CPUMapManager.SetExistingMapMeta<FurnaceInventory>(GCoord, null);
        }


        public enum InvIndex {
            Input = 0,
            Output = 1,
            Fuel = 2,
        }

        // This object will be serialized into the map meta data to store the inventory of the furnace
        public class FurnaceInventory : MaterialInventory {
            public StackInventory[] invs;

            [JsonIgnore]
            public GameObject root;

            [JsonIgnore]
            public StackInventory FuelInventory => invs[(int)InvIndex.Fuel];

            [JsonIgnore]
            public StackInventory InputInventory => invs[(int)InvIndex.Input];

            [JsonIgnore]
            public StackInventory OutputInventory => invs[(int)InvIndex.Output];
            private TextMeshProUGUI Temperature;


            [JsonIgnore]
            private FurnaceMaterial settings;
            [JsonIgnore]
            private FurnaceRecipeSearch RecipeSearch;


            [JsonIgnore] protected override Inventory[] Inventories => invs;
            protected override void InitializeSimulation() {
                Authoring.Is(out PlaceableStructureMat material);
                settings = (FurnaceMaterial)material;
                if (!NetworkManager.IsActingServer) return;
                Events.AddEventHandler(GameEvent.Apply_MaterialRecipe, Match);
                StartMeltingProcess(settings.FuelTag);
            }

            private void Match(object actor, object target, object context) {
                if (!GetPlayer(actor, out var player) || target is not int index) return;
                var recipes = Config.CURRENT.System.FurnaceFormulas.Reg;
                if ((uint)index >= recipes.Count) return;
                FurnaceRecipeSearch.MatchRecipe(recipes[index], invs, player);
                AfterInteraction();
                FlushChanges();
            }
            protected override void AfterInteraction() => StartMeltingProcess(settings.FuelTag);
            protected override void RefreshDisplay() => RecalculateTemperature();
            private bool melting;
            public FurnaceInventory() {
                //Do nothing: this is for newtonsoft deserializer
            }

            internal FurnaceInventory(int3 GCoord, int MaxInputSlotCount, int MaxOutputSlotCount, int MaxFuelSlotCount) : base(GCoord) {
                var invFuel = new StackInventory(MaxFuelSlotCount);
                var invInput = new StackInventory(MaxInputSlotCount);
                var invOutput = new StackInventory(MaxOutputSlotCount, 0);
                invs = new StackInventory[] { invInput, invOutput, invFuel };
            }

            public FurnaceInventory(MaterialData.MetaConstructor constructor, int3 GCoord,  int MaxInputSlotCount, int MaxOutputSlotCount, int MaxFuelSlotCount) : base(GCoord){
                var invFuel = new StackInventory(constructor, GCoord, MaxFuelSlotCount);
                var invInput = new StackInventory(constructor, GCoord, MaxInputSlotCount);
                var invOutput = new StackInventory(constructor, GCoord, MaxOutputSlotCount, 0);
                invs = new StackInventory[] { invInput, invOutput, invFuel };
            }
            
            public void StartMeltingProcess(TagRegistry.Tags fuelTag) {
                if (!NetworkManager.IsActingServer || !Initialized || melting) return;
                if (FurnaceFormula.GetMatchingFormula(fuelTag, FuelInventory, InputInventory, OutputInventory, out _) == null)
                    return;
                melting = true;
                LightFurnace();
                ArterraRuntime.MainCoroutines.Enqueue(UpdateRoutine());
            }

            protected override void CreateDisplay() {
                root = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Furnace/Furnace"));
                Temperature = root.transform.GetChild(0).GetChild(0).Find("Temperature").GetComponent<TextMeshProUGUI>();
                GameObject left = root.transform.GetChild(0).GetChild(0).Find("Fuel").gameObject;
                GameObject center = root.transform.GetChild(0).GetChild(0).Find("Input").gameObject;
                GameObject right = root.transform.GetChild(0).GetChild(0).Find("Output").gameObject;
                RecipeSearch = new FurnaceRecipeSearch(settings, root.transform, settings.MaxRecipeSlotCount, recipe => RequestRecipe(Config.CURRENT.System.FurnaceFormulas.Reg.IndexOf(recipe)));
                invs[(int)InvIndex.Fuel].InitializeHorizontalDisplay(left, false);
                invs[(int)InvIndex.Input].InitializeHorizontalDisplay(center, false);
                invs[(int)InvIndex.Output].InitializeVerticalDisplay(right, true);
                AudioManager.CreateEvent(settings.OpenSound, (float3)position);


                if (FurnaceFormula.GetMatchingFormula(settings.FuelTag, FuelInventory, InputInventory, OutputInventory, out _) == null) 
                    root.GetComponent<Image>().sprite = Resources.Load<Sprite>("Prefabs/GameUI/Furnace/FurnaceUnlit");
                else root.GetComponent<Image>().sprite = Resources.Load<Sprite>("Prefabs/GameUI/Furnace/FurnaceLit");
            }

            protected override void ReleaseDisplay() {
                if (root == null) return;
                AudioManager.CreateEvent(settings.CloseSound, (float3)position);
                foreach (var inv in invs)
                    inv.ReleaseStackDisplay();
                RecipeSearch?.Deactivate();
                GameObject.Destroy(root);
                Temperature = null;
                root = null;
            }

            private IEnumerator UpdateRoutine() {
                while (Initialized && NetworkManager.IsActingServer) {
                    yield return new WaitForSeconds(1.0f); // Update every second

                    if (!Initialized) break;
                    var formula = FurnaceFormula.GetMatchingFormula(
                        settings.FuelTag, FuelInventory, InputInventory, OutputInventory, out var inputIndices);

                    if (formula == null) {
                        PutOutFurnace();
                        yield break;
                    }

                    // Update FuelItem
                    var itemInfo = Config.CURRENT.Generation.Items;
                    int sourceCount = 0; int delta; 
                    for(int i = 0; i < FuelInventory.count; i++) {
                        Item.IItem item = FuelInventory.PeekItem(i);
                        if (item == null) continue;
                        if (!itemInfo.GetMostSpecificTag(settings.FuelTag, item.Index, out object _))
                            continue;
                        sourceCount++;
                    } 
                    sourceCount = math.max(sourceCount, 1);
                    float consumeRate = 1.0f / sourceCount;
                    for(int i = 0; i < FuelInventory.count; i++) {
                        Item.IItem item = FuelInventory.PeekItem(i);
                        if (item == null) continue;
                        if (!itemInfo.GetMostSpecificTag(settings.FuelTag, item.Index, out object prop))
                            continue;
                        var combustible = prop as CombustibleTag;
                        delta = CustomUtility.GetStaggeredDelta(item.UnitSize * combustible.BurningRate * consumeRate);
                        FuelInventory.RemoveStackableKey(item.Index, delta);
                    }
                    

                    for (int slot = 0; slot < inputIndices.Length; slot++) {
                        int index = inputIndices[slot];
                        IItem item = itemInfo.Retrieve(index).Item;
                        delta = CustomUtility.GetStaggeredDelta(item.UnitSize * formula.Inputs.value[slot].Rate);
                        InputInventory.RemoveStackableKey(index, delta);
                    }

                    foreach(var output in formula.Outputs.value) {
                        IItem item = Config.CURRENT.Generation.Items.Retrieve(formula.Index(output)).Item;
                        item.Create(formula.Index(output),(int)math.min(item.UnitSize * output.Rate, item.StackLimit));
                        OutputInventory.AddStackable(item);
                        RecalculateTemperature();
                        //Run out of output space
                        if (item.AmountRaw > 0) {
                            FlushChanges();
                            PutOutFurnace();
                            yield break;
                        }
                    }
                    FlushChanges();
                }
                melting = false;
            }

            public void RecalculateTemperature() {
                if (Temperature == null) return;
                float totalTemp = 0; int count = 0;
                for(int i = 0; i < FuelInventory.count; i++) {
                    Item.IItem item = FuelInventory.PeekItem(i);
                    if (item == null) continue;
                    if (!Config.CURRENT.Generation.Items.GetMostSpecificTag(settings.FuelTag, item.Index, out object prop))
                        continue;
                    var combustible = prop as CombustibleTag;
                    totalTemp += combustible.Temperature;
                    count++;
                }
                float fuelTemperature = totalTemp / math.max(count, 1);
                if (fuelTemperature == 0) Temperature.text = null;
                else Temperature.text = $"{fuelTemperature}°";
            }


            private void LightFurnace() {
                if (root != null) root.GetComponent<Image>().sprite = Resources.Load<Sprite>("Prefabs/GameUI/Furnace/FurnaceLit");
                var matInfo = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
                int litIndex = matInfo.RetrieveIndex(settings.LitFurnaceMaterial);
                MapData data = CPUMapManager.SampleMap(position);
                if (data.material == litIndex) return;
                data.material = litIndex;
                CPUMapManager.SetMap(data, position);
            }

            private void PutOutFurnace() {
                melting = false;
                if (root != null) root.GetComponent<Image>().sprite = Resources.Load<Sprite>("Prefabs/GameUI/Furnace/FurnaceUnlit");
                var matInfo = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
                int unlitIndex = matInfo.RetrieveIndex(settings.UnlitFurnaceMaterial);
                MapData data = CPUMapManager.SampleMap(position);
                if (data.material == unlitIndex) return;
                data.material = unlitIndex;
                CPUMapManager.SetMap(data, position);
            }

            protected override GameEvent OpenEvent => settings.OpenEvent;
            public override Sprite GetNavIcon() => Config.CURRENT.Generation.Textures.Retrieve(
                settings.Names.value[settings.DisplayIcon]).self;
            public override GameObject GetDispContent() => root;

        }
    }

    public class StackInventory : Inventory {
        private GameObject ExpandIcon;
        private bool HideOnEmpty;
        public int stackLimit;
        public int freeSlots;
        public int count;
        // Note: Do not name this parameter capacity or freeSlots, Newtonsoft then tries to supply it to the constructor
        // and will not overwrite it later even though it's a public field (this is stupid behavior)
        [JsonConstructor]
        public StackInventory(int stackLimit, int fs = 1) : base(fs) {
            this.stackLimit = stackLimit;
            this.freeSlots = fs;
            this.count = 0;
        }

        internal StackInventory(MaterialData.MetaConstructor constructor, int3 GCoord, int stackLimit, int fs = 1) : this(stackLimit, fs) {
            int seed = GCoord.x ^ GCoord.y ^ GCoord.z ^ this.GetHashCode();
            Unity.Mathematics.Random rng = Utils.CustomUtility.SeedRng(seed);

            for (int i = 0; i < stackLimit; i++) {
                IItem item = constructor.RollLoot(ref rng);
                if (item != null)
                    AddEntry(item, out int _);
            }
        }

        [JsonIgnore]
        public override int Capacity => stackLimit;
        public override IItem PeekItem(int index) {
            if (index < capacity) return base.PeekItem(index);
            return null;
        }

        public override void RemoveEntry(int slot) {
            if (Info[slot] == null) return;
            count--;
            if (count == 0 && HideOnEmpty && parent != null)
                parent.SetActive(false);

            base.RemoveEntry(slot);
            if (capacity <= freeSlots) return;
            slot++;
            while(slot < capacity && PeekItem(slot) != null) {
                IItem item = PeekItem(slot)?.Clone() as IItem;
                base.RemoveEntry(slot);
                base.AddEntry(item, slot - 1);
                slot++;
            }
            if (capacity - count <= freeSlots) return;
            ResizeStack((int)capacity - 1);
        }

        public override bool AddEntry(IItem entry, int index) {
            if (capacity < stackLimit) ResizeStack((int)capacity + 1);
            if(base.AddEntry(entry, index)) {
                if (entry == null) return true;
                if (HideOnEmpty && parent != null)
                    parent.SetActive(true);
                count++;
                return true;
            } else return false;
        }

        public override bool AddEntry(IItem entry, out int head){
            if (capacity < stackLimit) ResizeStack((int)capacity + 1);
            if(base.AddEntry(entry, out head)) {
                if (entry == null) return true;
                if (HideOnEmpty && parent != null)
                    parent.SetActive(true);
                count++;
                return true;
            } else return false;
        }

        private void ResizeStack(int SlotCount) {
            base.ResizeInventory(SlotCount);
            if(ExpandIcon == null) return;
            ExpandIcon.transform.SetAsLastSibling();
            ExpandIcon.SetActive(freeSlots > 0 && capacity < stackLimit);
        }

        public void RefreshReplicatedDisplay() {
            count = 0;
            foreach (var item in Info) if (item != null) count++;
            if (HideOnEmpty && parent != null) parent.SetActive(count != 0);
            if (ExpandIcon != null) {
                ExpandIcon.transform.SetAsLastSibling();
                ExpandIcon.SetActive(freeSlots > 0 && capacity < stackLimit);
            }
        }

        public void ReleaseStackDisplay() {
            if (ExpandIcon != null) GameObject.Destroy(ExpandIcon);
            ReleaseDisplay();
        }

        public void InitializeHorizontalDisplay(GameObject parent, bool HideOnEmpty) {
            ExpandIcon = Resources.Load<GameObject>("Prefabs/GameUI/Furnace/RightArrow");
            InitializeDisplay(parent);
            ExpandIcon = GameObject.Instantiate(ExpandIcon, Display.Object.transform);
            ExpandIcon.SetActive(freeSlots > 0 && capacity < stackLimit);
            this.HideOnEmpty = HideOnEmpty;
            parent.SetActive(!HideOnEmpty || (count != 0));
        }
        
        private GameObject parent => Display?.root.transform.parent.gameObject;

        public void InitializeVerticalDisplay(GameObject parent, bool HideOnEmpty) {
            ExpandIcon = Resources.Load<GameObject>("Prefabs/GameUI/Furnace/DownArrow");
            InitializeDisplay(parent);
            //Set to expand upwards from bottom
            Display.Transform.pivot = new Vector2(0, 0);
            
            ExpandIcon = GameObject.Instantiate(ExpandIcon, parent.transform);
            ExpandIcon.SetActive(freeSlots > 0 && capacity < stackLimit);
            this.HideOnEmpty = HideOnEmpty;
            parent.SetActive(!HideOnEmpty || (count != 0));
            
        }


    }

}
