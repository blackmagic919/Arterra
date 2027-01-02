using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Arterra.Configuration;
using Arterra.Data.Item;
using Arterra.Data.Structure;
using Arterra.Editor;
using UnityEngine;

namespace Arterra.Data.Intrinsic {
    internal sealed class ProcessingIngredients {
        private static readonly ConditionalWeakTable<List<Authoring>, CraftingIngredientLookup> TagLookups = new();
        private readonly List<Authoring> itemCatalogue;
        private readonly (int[] Items, int[] Preview, float Rate)[] slots;
        private readonly int[] selectionOrder;

        public bool IsCurrent => ReferenceEquals(itemCatalogue, Config.CURRENT.Generation.Items.Reg);
        public bool HasVariants { get; }

        public ProcessingIngredients(IEnumerable<(string Reference, float Rate)> inputs) {
            var items = Config.CURRENT.Generation.Items;
            itemCatalogue = items.Reg;
            slots = inputs.Select(input => {
                var tag = StructureData.DecodeTagEntry(input.Reference);
                if (tag == TagRegistry.Tags.None) {
                    string name = StructureData.DecodeMaterialEntry(input.Reference);
                    int[] exact = name.Length > 0 && items.Contains(name)
                        ? new[] { items.RetrieveIndex(name) }
                        : Array.Empty<int>();
                    return (exact, exact, input.Rate);
                }

                var lookup = TagLookups.GetValue(itemCatalogue, _ => new CraftingIngredientLookup(Config.CURRENT));
                var itemChoices = lookup.GetTaggedItems(tag, material: false);
                var materialChoices = lookup.GetTaggedItems(tag, material: true);
                return (itemChoices.Items.Concat(materialChoices.Items).Distinct().OrderBy(i => i).ToArray(),
                    itemChoices.Preview.Concat(materialChoices.Preview).Distinct().OrderBy(i => i).ToArray(), input.Rate);
            }).ToArray();
            selectionOrder = Enumerable.Range(0, slots.Length).OrderBy(i => slots[i].Items.Length).ToArray();
            HasVariants = slots.Any(slot => slot.Preview.Length > 1);
        }

        public static int OutputIndex(string reference) =>
            Config.CURRENT.Generation.Items.RetrieveIndex(StructureData.DecodeMaterialEntry(reference));

        public bool TryMatch(Inventory input, IReadOnlyCollection<int> existingOutputs, out int[] indices) {
            indices = null;
            var remaining = new HashSet<int>(input.EntryDict.Keys);
            if (existingOutputs != null) remaining.ExceptWith(existingOutputs);
            var choices = new int[slots.Length];
            if (!Match(0)) return false;
            indices = choices;
            return true;

            bool Match(int depth) {
                if (remaining.Count > slots.Length - depth) return false;
                if (depth == slots.Length) return true;

                int slot = selectionOrder[depth];
                foreach (int item in slots[slot].Items) {
                    if (!input.TryGetKey(item, out _)) continue;
                    bool needed = remaining.Remove(item);
                    choices[slot] = item;
                    if (Match(depth + 1)) return true;
                    if (needed) remaining.Add(item);
                }
                return false;
            }
        }

        public int[] ChooseForAutofill(Inventory input, Inventory output, Inventory primary, Inventory secondary, float normalization) {
            if (slots.Any(slot => slot.Items.Length == 0)) return null;

            var loaded = new Dictionary<int, int>();
            AddStock(input, loaded);
            var available = new Dictionary<int, int>(loaded);
            AddStock(output, available);
            AddStock(primary, available);
            AddStock(secondary, available);

            var choices = new int[slots.Length];
            foreach (int slot in selectionOrder) {
                int bestItem = -1;
                int bestLoaded = -1;
                int bestRequired = 0;
                float bestCoverage = -1;
                foreach (int item in slots[slot].Items) {
                    int required = Mathf.CeilToInt(slots[slot].Rate * normalization * itemCatalogue[item].Item.UnitSize);
                    available.TryGetValue(item, out int stock);
                    loaded.TryGetValue(item, out int inStation);
                    int alreadyLoaded = Math.Min(inStation, Math.Max(stock, 0));
                    float coverage = required > 0 ? Mathf.Clamp01((float)stock / required) : 1;
                    if (coverage < bestCoverage) continue;
                    if (coverage == bestCoverage && alreadyLoaded <= bestLoaded) continue;
                    bestItem = item;
                    bestLoaded = alreadyLoaded;
                    bestCoverage = coverage;
                    bestRequired = required;
                }

                choices[slot] = bestItem;
                available.TryGetValue(bestItem, out int remaining);
                available[bestItem] = remaining - bestRequired;
            }
            return choices;

            static void AddStock(Inventory inventory, Dictionary<int, int> stock) {
                if (inventory == null) return;
                foreach (var item in inventory.Info) {
                    if (item == null) continue;
                    stock.TryGetValue(item.Index, out int amount);
                    stock[item.Index] = amount + item.AmountRaw;
                }
            }
        }

        public IEnumerable<(int Index, float Amount)> Preview(int variant, float normalization) {
            foreach (var slot in slots) {
                if (slot.Preview.Length == 0) continue;
                yield return (slot.Preview[variant % slot.Preview.Length], slot.Rate * normalization);
            }
        }

        public static void FillPreview(Inventory inventory, IEnumerable<(int Index, float Amount)> entries) {
            var items = Config.CURRENT.Generation.Items;
            inventory.Clear();
            foreach (var (index, amount) in entries) {
                IItem item = items.Retrieve(index).Item;
                item.Create(index, Mathf.Max(Mathf.RoundToInt(amount * item.UnitSize), 1));
                inventory.AddEntry(item, out _);
            }
        }

        public static IEnumerator CyclePreview(Func<bool> active, Action<int> show) {
            for (int variant = 1; active(); variant++) {
                yield return new WaitForSecondsRealtime(Config.CURRENT.System.Crafting.value.RecipeVariantCycleSeconds);
                if (!active()) yield break;
                show(variant);
            }
        }
    }

#if UNITY_EDITOR
    internal abstract class ProcessingIngredientDrawer : UnityEditor.PropertyDrawer {
        public override float GetPropertyHeight(UnityEditor.SerializedProperty property, GUIContent label) =>
            UnityEditor.EditorGUIUtility.singleLineHeight * 2 + UnityEditor.EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect position, UnityEditor.SerializedProperty property, GUIContent label) {
            UnityEditor.EditorGUI.BeginProperty(position, label, property);
            var row = new Rect(position.x, position.y, position.width, UnityEditor.EditorGUIUtility.singleLineHeight);
            var index = property.FindPropertyRelative("Index");
            var names = new RegistryReferenceDrawer();
            string current = names.GetReferenceName(index);
            var button = UnityEditor.EditorGUI.PrefixLabel(row, label);
            if (GUI.Button(button, string.IsNullOrEmpty(current) ? "[Select]" : current, UnityEditor.EditorStyles.popup)) {
                RegistryReferenceDrawer.SetupRegistries();
                var items = Config.TEMPLATE.Generation.Items;
                var options = items.Reg.Select(item => StructureData.EncodeMaterialEntry(item.Name)).ToList();
                options.Insert(0, string.Empty);
                if (property.propertyPath.StartsWith("Inputs.", StringComparison.Ordinal)) {
                    var materials = Config.TEMPLATE.Generation.Materials.value.MaterialDictionary;
                    options.AddRange(items.TagRanges.Keys.Union(materials.TagRanges.Keys)
                        .Select(StructureData.EncodeTagEntry).OrderBy(name => name));
                }
                UnityEditor.PopupWindow.Show(button, new SearchablePopup(options, Math.Max(0, options.IndexOf(current)), (_, value) => {
                    names.SetReferenceName(index, value);
                    index.serializedObject.ApplyModifiedProperties();
                }));
            }
            row.y += row.height + UnityEditor.EditorGUIUtility.standardVerticalSpacing;
            UnityEditor.EditorGUI.PropertyField(row, property.FindPropertyRelative("Rate"));
            UnityEditor.EditorGUI.EndProperty();
        }
    }

    [UnityEditor.CustomPropertyDrawer(typeof(Furnace.FurnaceMaConversion))]
    internal sealed class FurnaceIngredientDrawer : ProcessingIngredientDrawer { }

    [UnityEditor.CustomPropertyDrawer(typeof(Mortar.MortarMaConversion))]
    internal sealed class MortarIngredientDrawer : ProcessingIngredientDrawer { }
#endif
}
