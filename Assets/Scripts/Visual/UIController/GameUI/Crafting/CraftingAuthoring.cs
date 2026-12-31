using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Arterra.Data.Item;
using Arterra.Data.Structure;
using Unity.Mathematics;
using System.Runtime.InteropServices;
using Arterra.Configuration;
using Arterra.Editor;
using Arterra.GamePlay.UI;

namespace Arterra.Data.Intrinsic{

    /// <summary> An authoring object for a crafting recipe allowing for it 
    /// to be created via Unity's Inspector. </summary>
    [Serializable]
    [CreateAssetMenu(menuName = "Settings/Crafting/Recipe")]
    public class CraftingAuthoring : Category<CraftingAuthoring>, ISlot {
        /// <summary> Ingredient and result references indexed by the recipe. <c>M:</c> selects a concrete
        /// material on the material grid or an item on the item grid. <c>T:</c> selects a tag in the same registry. </summary>
        public Option<List<string>> Names;
        /// <summary> The recipe that is being authored. </summary>
        public Option<CraftingRecipe> Recipe;

        /// <summary> Controls how recipes are created as UI slots. See <see cref="ISlot"/> for more information </summary>
        /// <param name="parent">The parent object containing the new slot</param>
        public void AttachDisplay(Transform parent, int recipeIndex) {
            UnityEngine.UI.Image image = parent.transform.GetChild(0).GetComponentInChildren<UnityEngine.UI.Image>();

            int resultIndex = ResolveResultIndex();
            IItem resultItem = Config.CURRENT.Generation.Items.Retrieve(resultIndex).Item;
            resultItem.Create(resultIndex, 0);
            image.sprite = Config.CURRENT.Generation.Textures.Retrieve(resultItem.TexIndex).self;
            image.color = new Color(1, 1, 1, 1);
        }

        /// <summary> Releases UI slot objects associated with this recipe. See <see cref="ISlot"/> for more information </summary>
        /// /// <param name="parent">The parent object containing the slot to be removed</param>
        public void ClearDisplay(Transform parent) {
            UnityEngine.UI.Image image = parent.transform.GetChild(0)?.GetComponentInChildren<UnityEngine.UI.Image>();
            if (image == null) return;
            image.sprite = null;
            image.color = new Color(0, 0, 0, 0);
        }

        private int ResolveResultIndex() =>
            Config.CURRENT.Generation.Items.RetrieveIndex(StructureData.DecodeMaterialEntry(Names.value[(int)Recipe.value.result.Index]));

        internal CraftingRecipe Compile(CraftingIngredientLookup lookup, int gridWidth) {
            var recipe = (CraftingRecipe)Recipe.value.Clone();
            CompileList(recipe.materials.value, material: true, (gridWidth + 1) * (gridWidth + 1));
            CompileList(recipe.items.value, material: false, gridWidth * gridWidth);
            recipe.result.Index = (uint)ResolveResultIndex();
            return recipe;

            void CompileList(List<CraftingRecipe.Ingredient> entries, bool material, int size) {
                if (entries.Count > size) entries.RemoveRange(size, entries.Count - size);
                while (entries.Count < size) entries.Add(default);

                for (int slot = 0; slot < size; slot++) {
                    var entry = entries[slot];
                    if (entry.Amount <= 0) continue;

                    string reference = Names.value[entry.Index];
                    var tag = StructureData.DecodeTagEntry(reference);
                    if (tag != TagRegistry.Tags.None) {
                        var choices = lookup.GetTaggedItems(tag, material);
                        if (choices.Preview.Length == 0)
                            throw new InvalidOperationException($"Recipe '{Name}' has no crafting ingredients for '{reference}'.");
                        recipe.SetAlternatives(material, slot, choices);
                        entry.Index = choices.Preview[0];
                    } else {
                        entry.Index = lookup.GetExactItem(StructureData.DecodeMaterialEntry(reference), material);
                        if (entry.Index < 0)
                            throw new InvalidOperationException($"Recipe '{Name}' has an invalid ingredient '{reference}'.");
                    }
                    entries[slot] = entry;
                }
            }
        }
    }

    internal sealed class CraftingIngredientLookup {
        private readonly Catalogue<Authoring> items;
        private readonly Catalogue<Arterra.Data.Material.MaterialData> materials;
        private readonly int[] materialByItem;
        private readonly Dictionary<int, List<int>> itemsByMaterial = new();
        private readonly Dictionary<(TagRegistry.Tags, bool), (int[] Items, int[] Preview)> taggedItems = new();

        public CraftingIngredientLookup(Config config) {
            items = config.Generation.Items;
            materials = config.Generation.Materials.value.MaterialDictionary;
            materialByItem = new int[items.Count()];
            for (int item = 0; item < items.Count(); item++) {
                materialByItem[item] = -1;
                if (items.Retrieve(item) is not PlaceableItem placeable) continue;
                if (string.IsNullOrEmpty(placeable.MaterialName) || !materials.Contains(placeable.MaterialName)) continue;
                int material = materials.RetrieveIndex(placeable.MaterialName);
                materialByItem[item] = material;
                if (!itemsByMaterial.TryGetValue(material, out var candidates)) {
                    candidates = new List<int>();
                    itemsByMaterial.Add(material, candidates);
                }
                candidates.Add(item);
            }
        }

        public int GetExactItem(string name, bool material) {
            if (!material) return items.Contains(name) ? items.RetrieveIndex(name) : -1;
            if (!materials.Contains(name)) return -1;
            return GetMaterialItem(materials.RetrieveIndex(name));
        }

        private int GetMaterialItem(int material) {
            if (!itemsByMaterial.TryGetValue(material, out var candidates)) return -1;
            string name = materials.RetrieveName(material);
            if (!items.Contains(name)) return candidates[0];
            int item = items.RetrieveIndex(name);
            return materialByItem[item] == material ? item : candidates[0];
        }

        public (int[] Items, int[] Preview) GetTaggedItems(TagRegistry.Tags tag, bool material) {
            var key = (tag, material);
            if (taggedItems.TryGetValue(key, out var candidates)) return candidates;
            var ranges = material ? materials.TagRanges : items.TagRanges;
            IEnumerable<int> indices = ranges.TryGetValue(tag, out var segments)
                ? segments.SelectMany(range => Enumerable.Range(range.x, range.y - range.x)).Distinct().OrderBy(index => index)
                : Enumerable.Empty<int>();
            if (material) {
                var available = indices.Where(itemsByMaterial.ContainsKey).ToArray();
                candidates = (available.SelectMany(index => itemsByMaterial[index]).ToArray(),
                    available.Select(GetMaterialItem).ToArray());
            } else {
                int[] available = indices.ToArray();
                candidates = (available, available);
            }
            taggedItems.Add(key, candidates);
            return candidates;
        }

        public double Normalize(int index, bool material) {
            if (index < 0) return 0;
            return material ? (double)Math.Max(0, materialByItem[index]) / materials.Count() : (double)index / items.Count();
        }
    }

    /// <summary> A recipe describing a configuration of materials on the crafting grid
    /// that will create a specific item. Modifying recipes create an unfair advantage
    /// or upend the difficulty progression. </summary>
    [Serializable]
    public class CraftingRecipe : ICloneable {
        /// <summary> The materials that must be matched to successfully craft this recipe. Materials
        /// correspond to a grid of points whose size is dictated by <see cref="Crafting.GridWidth"/>.
        /// This grid must match the player's crafting grid for the recipe to be considered
        /// craftable and the result to be obtained. </summary> 
        public Option<List<Ingredient>> materials;
        /// <summary> The items that must be matched to successfully craft this recipe. Items
        /// correspond to the slots between the grid lines dictated by <see cref="Crafting.GridWidth"/>.
        /// These slots must match the player's crafting slots for the recipe to be considered
        /// craftable and the result to be obtained. </summary> 
        public Option<List<Ingredient>> items;
        /// <summary> If the recipe can be crafted, the result that is given to the player if the recipe is crafted.
        /// <see cref="Result"/> for more information. </summary>
        public Result result;
        /// <summary> Whether or not the recipe can be extended for quantities less than the minimum required amount</summary>
        public bool NoSubUnitCreation;

        [NonSerialized] private Dictionary<(bool Material, int Slot), (int[] Items, int[] Preview)> alternatives;
        [JsonIgnore] internal int TaggedSlotCount => alternatives?.Count ?? 0;
        [JsonIgnore] internal bool HasVariants => alternatives?.Values.Any(choices => choices.Preview.Length > 1) == true;

        internal void SetAlternatives(bool material, int slot, (int[] Items, int[] Preview) choices) {
            alternatives ??= new();
            alternatives.Add((material, slot), choices);
        }

        internal bool Matches(bool material, int slot, int itemIndex) {
            if (alternatives != null && alternatives.TryGetValue((material, slot), out var choices))
                return Array.IndexOf(choices.Items, itemIndex) >= 0;
            var entries = material ? materials.value : items.value;
            return entries[slot].Index == itemIndex;
        }

        internal CraftingRecipe Preview(int step) {
            if (step == 0 || alternatives == null) return this;
            var preview = (CraftingRecipe)Clone();
            foreach (var pair in alternatives) {
                var entries = pair.Key.Material ? preview.materials.value : preview.items.value;
                var entry = entries[pair.Key.Slot];
                var choices = pair.Value.Preview;
                entry.Index = choices[step % choices.Length];
                entries[pair.Key.Slot] = entry;
            }
            return preview;
        }


        /// <summary> The result item of the recipe. This is the actual item given to the player if the recipe is crafted.
        /// Obtained by retrieving the item indicated by <see cref="ResultIndex"/> from the item registry. </summary>
        [JsonIgnore]
        public IItem ResultItem {
            get {
                Catalogue<Authoring> reg = Config.CURRENT.Generation.Items;
                return reg.Retrieve((int)result.Index).Item;
            }
        }

        /// <summary>
        /// A structure representing the information
        /// of a single ingredient in a recipe.
        /// </summary>
        [Serializable] [StructLayout(LayoutKind.Sequential)]
        public struct Ingredient {
            /// <summary> An authoring index into the recipe's names, or the representative item index after compilation.
            /// Ignored when Amount is zero. </summary>
            public int Index;
            /// <summary> The amount of unit material that will be used to create a unit amount of 
            /// result. If <see cref="NoSubUnitCreation"/> is true, the amount that must be present
            /// to create the recipe. </summary>
            public float Amount;
            /// <exclude />
            [NonSerialized][HideInInspector]
            [JsonIgnore][UIHidden]
            public uint flags;
        }


        /// <summary> The result of a recipe. Indicates what is given to the player if the recipe is crafted. </summary>
        [Serializable]
        public struct Result {
            /// <summary>
            /// The bitmap containing the result's information. The low 2-bytes indicate the 
            /// <see cref="Index"/> and the high 2-bytes indicate the <see cref="Multiplier"/>.
            /// </summary>
            [HideInInspector] public uint data;
            /// <summary>
            /// The index within the <see cref="Names"> name registry </see> of the name of the entry
            /// within the external <see cref="Config.GenerationSettings.Items"> item registry </see> of the item
            /// that is given to the player if the recipe is crafted. 
            /// </summary>
            [JsonIgnore]
            public uint Index {
                readonly get => (data >> 16) & 0xFFFF;
                set => data = (data & 0x0000FFFF) | (value << 16);
            }
            /// <summary> When an item is crafted, the amount of the item that is created is taken by adding all the 
            /// amounts of materials used in creating the recipe and multiplying it by the multiplier. </summary>
            [JsonIgnore]
            public float Multiplier {
                readonly get => (float)(data & 0xFFFF) / 0xFF;
                set => data = (data & 0xFFFF0000) | (((uint)math.round(value * 0xFF)) & 0xFFFF);
            }
        }

        public object Clone() {
            CraftingRecipe newRecipe = new CraftingRecipe();
            newRecipe.materials.value = materials.value == null ? new List<Ingredient>() : new List<Ingredient>(materials.value);
            newRecipe.items.value = items.value == null ? new List<Ingredient>() : new List<Ingredient>(items.value);
            newRecipe.result = result;
            newRecipe.NoSubUnitCreation = NoSubUnitCreation;
            newRecipe.alternatives = alternatives;
            return newRecipe;
        }
    }
}

namespace Arterra.Editor {
#if UNITY_EDITOR
    using Arterra.Data.Intrinsic;
    internal static class RecipeNamePicker {
        public static void Draw(Rect position, GUIContent label, SerializedProperty index, bool material, bool allowTags, RegistryReferenceDrawer names) {
            Rect button = EditorGUI.PrefixLabel(position, label);
            string current = names.GetReferenceName(index);
            if (!GUI.Button(button, string.IsNullOrEmpty(current) ? "[Select]" : current, EditorStyles.popup)) return;

            RegistryReferenceDrawer.SetupRegistries();
            ICatalgoue catalogue = material
                ? Config.TEMPLATE.Generation.Materials.value.MaterialDictionary
                : Config.TEMPLATE.Generation.Items;
            var options = Enumerable.Range(0, catalogue.Count())
                .Select(i => StructureData.EncodeMaterialEntry(catalogue.RetrieveName(i))).ToList();
            options.Insert(0, string.Empty);
            if (allowTags) options.AddRange(catalogue.TagRanges.Keys.OrderBy(tag => tag.ToString()).Select(StructureData.EncodeTagEntry));

            PopupWindow.Show(button, new SearchablePopup(options, Math.Max(0, options.IndexOf(current)), (_, value) => {
                names.SetReferenceName(index, value);
                index.serializedObject.ApplyModifiedProperties();
            }));
        }
    }

    [CustomPropertyDrawer(typeof(CraftingRecipe.Ingredient))]
    public class RecipeIngredientDrawer : PropertyDrawer {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) {
            EditorGUI.BeginProperty(position, label, property);
            Rect row = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            bool material = property.propertyPath.Contains(".materials.");
            RecipeNamePicker.Draw(row, label, property.FindPropertyRelative("Index"), material, allowTags: true,
                new RegistryReferenceDrawer());
            row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
            EditorGUI.PropertyField(row, property.FindPropertyRelative("Amount"));
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing;
    }

    [CustomPropertyDrawer(typeof(CraftingRecipe.Result))]
    public class RecipeResultDrawer : PropertyDrawer {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) {
            EditorGUI.BeginProperty(position, label, property);
            var data = property.FindPropertyRelative("data");
            Rect row = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);

            RecipeNamePicker.Draw(row, label, data, material: false, allowTags: false,
                new RegistryReferenceDrawer { BitMask = 0xFFFF, BitShift = 16 });
            row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
            EditorGUI.BeginChangeCheck();
            float multiplier = EditorGUI.FloatField(row, "Multiplier", (data.uintValue & 0xFFFF) / 255f);
            if (EditorGUI.EndChangeCheck())
                data.uintValue = (data.uintValue & 0xFFFF0000) | ((uint)Mathf.Round(multiplier * 255f) & 0xFFFF);

            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing;
    }
#endif
}
