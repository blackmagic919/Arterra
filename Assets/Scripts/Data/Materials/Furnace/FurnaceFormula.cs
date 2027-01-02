using Arterra.Data.Entity.Behavior;
using Arterra.GamePlay;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Arterra.Data.Item;
using Arterra.Data.Material;
using Arterra.Configuration;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Editor;
using Arterra.Core;

namespace Arterra.Data.Intrinsic.Furnace {
    /// <summary>
    /// A structure defining how a material is converted in a furnace.
    /// 
    /// This conversion can be used for input materials being smelted or output materials being produced.
    /// </summary>
    [Serializable]
    public struct FurnaceMaConversion {
        /// <summary>
        /// The index into the formula's encoded names.
        /// </summary>
        [RegistryReference("Items")]
        public int Index;

        /// <summary>
        /// The rate of amount per second at which the material is converted or being converted to.
        /// </summary>
        public float Rate;
    }

    [Serializable]
    [CreateAssetMenu(menuName = "Settings/Furnace/FurnaceFormula")]
    public class FurnaceFormula : Category<FurnaceFormula>, ISlot {
        /// <summary> Ingredient and result references. <c>M:</c> selects an exact item.
        /// <c>T:</c> selects a tag for ingredients. </summary>
        public Option<List<string>> Names;

        public float StartTemperature;
        public float EndTemperature;
        public Option<List<FurnaceMaConversion>> Inputs;
        public Option<List<FurnaceMaConversion>> Outputs;
        private ProcessingIngredients inputs;
        internal ProcessingIngredients Ingredients {
            get {
                if (inputs == null || !inputs.IsCurrent)
                    inputs = new ProcessingIngredients(Inputs.value.Select(input => (Names.value[input.Index], input.Rate)));
                return inputs;
            }
        }

        public override void OnValidate() {
            base.OnValidate();
            inputs = null;
        }

        public int Index(FurnaceMaConversion conversion) => ProcessingIngredients.OutputIndex(Names.value[conversion.Index]);

        private bool IsMatch(TagRegistry.Tags fuelTag, StackInventory fuelItems, StackInventory inputItems,
            StackInventory outputItems, out int[] inputs) {
            inputs = null;
            if (Inputs.value.Count != inputItems.count) return false;
            if (!Ingredients.TryMatch(inputItems, null, out var matchedInputs)) return false;

            var itemInfo = Config.CURRENT.Generation.Items;
            // Check fuelTime temperature matching
            float totalTemp = 0; int count = 0;
            for(int i = 0; i < fuelItems.count; i++) {
                IItem item = fuelItems.PeekItem(i);
                if (item == null) continue;
                if (!itemInfo.GetMostSpecificTag(fuelTag, item.Index, out object prop))
                    continue;
                var combustible = prop as CombustibleTag;
                totalTemp += combustible.Temperature;
                count++;
            }
            float fuelTemperature = totalTemp / math.max(count, 1);
            if (fuelTemperature < StartTemperature) return false;
            if (fuelTemperature > EndTemperature) return false;


            // Check output items matching. The output either match with the formula or is empty
            if (outputItems.count > 0) {
                if (Outputs.value.Count != outputItems.count) return false;

                foreach (var output in Outputs.value) {
                    if (!outputItems.TryGetKey(Index(output), out _))
                    return false;
                }
            }

            inputs = matchedInputs;
            return true;
        }

        public static FurnaceFormula GetMatchingFormula(TagRegistry.Tags fuelTag, StackInventory fuelItems,
            StackInventory inputItems, StackInventory outputItems, out int[] inputs) {
            foreach (var formula in Config.CURRENT.System.FurnaceFormulas.Reg) {
                if (formula.IsMatch(fuelTag, fuelItems, inputItems, outputItems, out inputs)) return formula;
            }
            inputs = null;
            return null;
        }

        private ScrollingResultDisplay Display;
        /// <summary> Controls how recipes are created as UI slots. See <see cref="ISlot"/> for more information </summary>
        /// <param name="parent">The parent object containing the new slot</param>
        public void AttachDisplay(Transform parent, int recipeIndex) {
            Display?.Release();
            Display = new ScrollingResultDisplay(parent, Outputs.value.Select(s => Index(s)).ToList());
        }

        /// <summary> Releases UI slot objects associated with this recipe. See <see cref="ISlot"/> for more information </summary>
        /// /// <param name="parent">The parent object containing the slot to be removed</param>
        public void ClearDisplay(Transform parent) {
            Display?.Release();
            Display = null;
        }
    }
    public class FurnaceRecipeSearch {
        private Transform Menu;
        private Animator animator;
        private TMP_InputField SearchInput;
        private Transform SearchContainer;
        private HoverMoveButton ToggleSearch;
        private RegistrySearchDisplay<FurnaceFormula> RecipeSearch;
        private Transform RecipeDisplay;
        private FurnaceFormula ActiveRecipe = null;
        private AnimatorAwaitTask ClosingTask;
        private StackInventory[] InvDisplays;
        private TextMeshProUGUI FuelTemp;
        private IngredientTable IngredientList;
        private int previewVersion;
        public FurnaceRecipeSearch(FurnaceMaterial settings, Transform furnaceMenu, int numFormulas, Action<FurnaceFormula> matchRecipe) {
            Menu = furnaceMenu.transform.Find("SearchArea");
            SearchInput = Menu.Find("SearchBar").GetComponentInChildren<TMP_InputField>();
            SearchContainer = Menu.Find("RecipeShelf").GetChild(0).GetChild(0);
            RecipeDisplay = Menu.Find("RecipeDisplay");
            animator = Menu.GetComponent<Animator>();

            Transform searchButton = furnaceMenu.transform.Find("ExpandSearch");
            ToggleSearch = searchButton.GetComponent<HoverMoveButton>();
            ToggleSearch.AddClickListener(Toggle);


            Registry<FurnaceFormula> registry = Registry<FurnaceFormula>.FromCatalogue(Config.CURRENT.System.FurnaceFormulas);
            GridUIManager RecipeContainer = new GridUIManager(SearchContainer.gameObject,
                Indicators.RecipeSelections.Get,
                Indicators.RecipeSelections.Release,
                numFormulas
            );
            
            RecipeSearch = new RegistrySearchDisplay<FurnaceFormula>(
                registry, Menu, SearchInput, RecipeContainer
            );
            Button prevButton = Menu.Find("PreviousPage").GetComponent<Button>();
            Button nextButton = Menu.Find("NextPage").GetComponent<Button>();
            RecipeSearch.AddPaginateButtons(prevButton, nextButton);
            Deactivate();

            Button ReturnButton = RecipeDisplay.Find("Return").GetComponent<Button>();
            ReturnButton.AddClickListener(() => DeactivateRecipeDisplay());
            SearchInput.onValueChanged.AddListener(DeactivateRecipeDisplay);

            var invInput = new StackInventory(settings.MaxInputSlotCount);
            var invOutput = new StackInventory(settings.MaxOutputSlotCount, 0);
            InvDisplays = new StackInventory[] { invInput, invOutput };
            Transform displayFurnace = RecipeDisplay.transform.Find("Furnace");
            FuelTemp = displayFurnace.Find("Fuel").GetComponent<TextMeshProUGUI>();
            GameObject center = displayFurnace.Find("Input").gameObject;
            GameObject right = displayFurnace.Find("Output").gameObject;
            InvDisplays[(int)FurnaceMaterial.InvIndex.Input].InitializeHorizontalDisplay(center, false);
            InvDisplays[(int)FurnaceMaterial.InvIndex.Output].InitializeVerticalDisplay(right, true);
            Button MatchButton = displayFurnace.GetComponent<Button>();
            MatchButton.AddClickListener(() => {
                matchRecipe(ActiveRecipe);
                EventSystem.current.SetSelectedGameObject(null);
            });
        }

        private void Toggle() {
            if (Menu.gameObject.activeSelf) {
                Deactivate();
            } else Activate();
        }

        public void Activate() {
            ClosingTask?.Disable();
            RecipeSearch.Activate();
            animator.SetBool("IsOpen", true);
            ToggleSearch.Lock();
            
                InputPoller.AddBinding(new ActionBind("Select", FormulaMenuSelect,
                    ActionBind.Exclusion.None, ActionBind.Policy.Down),
                    "MAT::FurnaceSearch:SEL", "3.5::Window");
            
        }


        public void Deactivate() {
            ToggleSearch.Unlock();
            animator.SetBool("IsOpen", false);
            ClosingTask?.Disable();
            ClosingTask = new AnimatorAwaitTask(animator, "ClosedAnim", () => {
                //Does nothing if not bound :)
                InputPoller.RemoveBinding("MAT::FurnaceSearch:SEL", "3.5::Window");
                DeactivateRecipeDisplay();
                RecipeSearch.Deactivate();
                Menu.gameObject.SetActive(false);
            }); ClosingTask.Invoke();
        }

        private void FormulaMenuSelect(float _) {
            if (!SearchContainer.gameObject.activeSelf) return;
            if (!RecipeSearch.GridContainer.GetMouseSelected(out int index))
                return;
            ActivateRecipeDisplay(RecipeSearch.SlotEntries[index]);
        }

        public void ActivateRecipeDisplay(FurnaceFormula template) {
            if (template == null) return;
            SearchContainer.gameObject.SetActive(false);
            RecipeDisplay.gameObject.SetActive(true);
            ActiveRecipe = template;
            FuelTemp.text = $"{template.StartTemperature}° - {template.EndTemperature}°";

            int version = ++previewVersion;
            float normalization = DisplayNormalizationFactor(template);
            var outputs = template.Outputs.value.Select(output => (template.Index(output), output.Rate * normalization)).ToList();
            ProcessingIngredients.FillPreview(InvDisplays[(int)FurnaceMaterial.InvIndex.Output], outputs);
            DisplayVariant(0);
            if (template.Ingredients.HasVariants)
                ArterraRuntime.MainCoroutines.Enqueue(ProcessingIngredients.CyclePreview(
                    () => RecipeDisplay != null && ActiveRecipe == template && previewVersion == version, DisplayVariant));

            void DisplayVariant(int variant) {
                var inputs = template.Ingredients.Preview(variant, normalization).ToList();
                ProcessingIngredients.FillPreview(InvDisplays[(int)FurnaceMaterial.InvIndex.Input], inputs);
                IngredientList?.ReleaseIngredientList();
                IngredientList = new IngredientTable(RecipeDisplay.Find("IngredientTable"), inputs.Concat(outputs).ToList());
            }
        }

        public void DeactivateRecipeDisplay(string _ = null) {
            SearchContainer.gameObject.SetActive(true);
            RecipeDisplay.gameObject.SetActive(false);
            IngredientList?.ReleaseIngredientList();
            ActiveRecipe = null;
        }

        private static float DisplayNormalizationFactor(FurnaceFormula formula) {
            float minOutput = float.MaxValue;
            foreach(FurnaceMaConversion c in formula.Outputs.value) {
                minOutput = math.min(minOutput, c.Rate);
            } return 1 / minOutput;
        }

        public static void MatchRecipe(FurnaceFormula recipe, StackInventory[] FurnaceInvs, PlayerInventoriesBehavior player) {
            if (recipe == null) return;
            float normalization = DisplayNormalizationFactor(recipe);
            int[] inputIndices = recipe.Ingredients.ChooseForAutofill(
                FurnaceInvs[(int)FurnaceMaterial.InvIndex.Input], FurnaceInvs[(int)FurnaceMaterial.InvIndex.Output],
                player.Primary, player.Secondary, normalization);
            if (inputIndices == null) return;
            Dictionary<int, int> Deficit = new Dictionary<int, int>();
            Dictionary<int, int> Surplus = new Dictionary<int, int>();
            Catalogue<Authoring> itemInfo = Config.CURRENT.Generation.Items;

            uint offset = 0;
            bool alreadyMatch = true; float maxBatchPossible = float.MaxValue;
            uint tempCapacity = FurnaceInvs[0].capacity + FurnaceInvs[1].capacity + FurnaceInvs[2].capacity;
            Inventory tempInv = new Inventory(2 * (int)tempCapacity);
            FurnaceInvs[0].CopyTo(tempInv, 0, 0); offset += FurnaceInvs[0].capacity;
            FurnaceInvs[1].CopyTo(tempInv, 0, (int)offset); offset += FurnaceInvs[0].capacity;
            
            AccumulateRequiredIngredients(FurnaceInvs[(int)FurnaceMaterial.InvIndex.Input], recipe.Inputs.value);
            AccumulateInvSurplus(FurnaceInvs[(int)FurnaceMaterial.InvIndex.Output]);
            FurnaceInvs[0].Clear(); FurnaceInvs[1].Clear();

            //Aquire items from inventory
            foreach (int item in Deficit.Keys) {
                if (!Surplus.TryGetValue(item, out int surplus))
                    surplus = 0;

                int required = Deficit[item];
                if (alreadyMatch) required = Mathf.FloorToInt(required * maxBatchPossible);
                if (surplus > required) continue;
                surplus += player.RemoveStackable(required - surplus, item,
                    OnRemoved: item => tempInv.AddStackable(item));
                Surplus[item] = surplus;
            }

            PlaceRequiredIngredients(FurnaceInvs[(int)FurnaceMaterial.InvIndex.Input], recipe.Inputs.value);

            //Dispose of temporaryInventory
            for(int i = 0; i < tempInv.capacity; i++) {
                IItem item = tempInv.Info[i];
                if (item == null) continue;
                item = item.Clone() as IItem;
                player.AddItem(item);
                tempInv.RemoveEntry(i);
            }

            void AccumulateInvSurplus(Inventory inv) {
                for (int i = 0; i < inv.Capacity; i++) {
                    IItem item = inv.PeekItem(i);

                    if (item != null) {
                        if (Surplus.ContainsKey(item.Index)) {
                            Surplus[item.Index] += item.AmountRaw;
                        } else Surplus[item.Index] = item.AmountRaw;
                    }
                }
            }

            void AccumulateRequiredIngredients(Inventory inv, List<FurnaceMaConversion> ingList) {
                AccumulateInvSurplus(inv);
                for (int i = 0; i < ingList.Count; i++) {
                    FurnaceMaConversion ing = ingList[i];
                    IItem item = inv.PeekItem(i);
                    int index = inputIndices[i];

                    if (ing.Rate <= 0)
                        alreadyMatch &= item == null;
                    else {
                        //Init so we can query valid UnitSize
                        if (item == null || item.Index != index) {
                            item = itemInfo.Retrieve(index).Item;
                            item.Create(index, 0);
                        }

                        int required = Mathf.CeilToInt(ing.Rate * normalization * item.UnitSize);
                        alreadyMatch &= item.AmountRaw >= required; //Not possible if Index != ing.Index
                        maxBatchPossible = math.min(item.StackLimit / required, maxBatchPossible);
                        if (Deficit.ContainsKey(item.Index)) Deficit[index] += required;
                        else Deficit[index] = required;
                    }
                }
            }

            void PlaceRequiredIngredients(Inventory dest, List<FurnaceMaConversion> ingList) {
                for (int i = 0; i < ingList.Count; i++) {
                    FurnaceMaConversion ing = ingList[i];
                    int index = inputIndices[i];

                    if (ing.Rate <= 0) continue;
                    IItem item = itemInfo.Retrieve(index).Item;
                    item.Create(index, 0);
                    float req = ing.Rate * normalization * item.UnitSize;
                    int amount = Mathf.CeilToInt(Surplus[index] * req / Deficit[index]);
                    tempInv.RemoveStackableKey(index, amount, item => {
                        if (dest.PeekItem(i) == null) dest.AddEntry(item, i);
                        else dest.Info[i].AmountRaw += item.AmountRaw;
                    });
                }   
            }
        }
    }
}
