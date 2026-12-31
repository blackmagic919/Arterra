using System;
using Newtonsoft.Json;
using Arterra.GamePlay;
using Arterra.Data.Entity.Behavior;
using Arterra.Data.Player;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;
using Arterra.Configuration;
using Arterra.Data.Item;
using Arterra.Data.Intrinsic;
using Arterra.Engine.Terrain;
using Arterra.Engine.Audio;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Core.Events;
using Arterra.Core.Storage;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Data.Entity.Behavior {
    public sealed class PlayerCraftingBehavior : SpeciesBehavior, PanelNavbarManager.INavPanel {
        public Inventory Materials;
        public Inventory Items;
        private CraftingRecipe[] recipes;
        private CraftingIngredientLookup ingredientLookup;
        private int[] craftOrder;

        public override void AddBehaviorDependencies(System.Collections.Generic.Dictionary<Behaviors, int> hierarchy) {
            hierarchy.TryAdd(Behaviors.PlayerInventories, hierarchy.Count);
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            this.self = self;
            self.Register(this);
            self.Is(out inventories);

            settings = Config.CURRENT.System.Crafting;
            Materials ??= new Inventory(AxisWidth * AxisWidth);
            Items ??= new Inventory(GridWidth * GridWidth);
            ingredientLookup = new CraftingIngredientLookup(Config.CURRENT);
            recipes = settings.Recipes.Reg.Select(recipe => recipe.Compile(ingredientLookup, GridWidth)).ToArray();
            craftOrder = Enumerable.Range(0, recipes.Length).OrderBy(index => recipes[index].TaggedSlotCount).ToArray();

            Materials.AddCallbacks(SetupContext, SetupContext);
            Items.AddCallbacks(SetupContext, SetupContext);
            Materials.ReapplyHandles();
            Items.ReapplyHandles();
            if (!self.IsAuthority) return;
            self.eventCtrl.AddEventHandler(GameEvent.Apply_Craft, HandleCraft);
            self.eventCtrl.AddEventHandler(GameEvent.Apply_MatchRecipe, HandleMatchRecipe);
            self.eventCtrl.AddEventHandler(GameEvent.Apply_ClearCrafting, HandleClear);
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            Initialize(self, setting, GCoord);

        public override void Disable(BehaviorEntity.Animal self) {
            DisposeVisual(self);
            Materials?.UnapplyHandles();
            Items?.UnapplyHandles();
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_Craft, HandleCraft);
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_MatchRecipe, HandleMatchRecipe);
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_ClearCrafting, HandleClear);
        }

        private ItemContext SetupContext(ItemContext context) =>
            context.SetupScenario(self, ItemContext.Scenario.ActivePlayerCraftingGrid);

        private void HandleCraft(object source, object target, object context) {
            CraftRecipe(inventories, self, out int insufficientRecipe);
            if (insufficientRecipe >= 0) self.eventCtrl.RaiseEvent(GameEvent.Entity_CraftInsufficient,
                self.info.rtEntityId, null, insufficientRecipe);
        }

        private void HandleMatchRecipe(object source, object target, object context) {
            if (context is (int recipe, int step) && step >= 0) 
                MatchRecipeInternal(recipe, step, inventories);
        }

        private void HandleClear(object source, object target, object context) => Clear(inventories.AddItem);

        private BehaviorEntity.Animal self;
        private PlayerInventoriesBehavior inventories;
        private Crafting settings;
        [JsonIgnore] public CraftingRecipeSearch RecipeSearch;

        private GameObject craftingMenu;
        [JsonIgnore] public Display Rendering;

        private ComputeBuffer craftingBuffer;
        private int TotalGrids;

        [JsonIgnore] public int GridWidth => settings.GridWidth;
        internal int AxisWidth => GridWidth + 1;
        internal int GridCount => AxisWidth * AxisWidth;
        internal float RecipeVariantCycleSeconds => settings.RecipeVariantCycleSeconds;
        private int2 GridSize => (int2)(float2)(Rendering.crafting.display.Transform.sizeDelta
            * Rendering.crafting.display.Transform.lossyScale) / GridWidth;
        private int lastCraftSoundFrame = -1;

        // Start is called before the first frame update
        public override void InitializeVisual(BehaviorEntity.Animal self) {
            if (!self.IsOwner || craftingMenu != null) return;
            craftingMenu = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Crafting/CraftingMenu"), GameUIManager.UIHandle.transform);
            TotalGrids = 0;

            Rendering = new Display(craftingMenu, settings.NumMaxSelections, GridWidth, ref TotalGrids);
            RecipeSearch = new CraftingRecipeSearch(this, craftingMenu.transform, ref TotalGrids);
            craftingBuffer = new ComputeBuffer(TotalGrids * GridCount, sizeof(uint) * 2 + sizeof(float), ComputeBufferType.Structured, ComputeBufferMode.Dynamic);
            Rendering.InitializeSelectionPts(GridWidth, GridSize);

            BindInventories();
            craftingMenu.SetActive(false);

            UnityEngine.Material mat = Rendering.crafting.display.Display.materialForRendering;
            mat.SetBuffer("CraftingInfo", craftingBuffer);
            mat.SetFloat("GridWidth", GridWidth);
            PanelNavbarManager.Add(this, "Crafting");
        }

        public void Release() => DisposeVisual(self);

        public override void DisposeVisual(BehaviorEntity.Animal self) {
            if (craftingMenu == null) return;
            if (craftingMenu.activeSelf) Deactivate();
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_CraftInsufficient, FlashIndicator);
            PanelNavbarManager.Remove("Crafting", release: false);
            RecipeSearch?.Release();
            craftingBuffer?.Release();
            craftingBuffer = null;
            GameObject.Destroy(craftingMenu);
            craftingMenu = null;
        }

        public Sprite GetNavIcon() => Config.CURRENT.Generation.Textures.Retrieve(settings.DisplayIcon).self;
        public GameObject GetDispContent() => craftingMenu;

        public void Activate() {
            self.eventCtrl.AddEventHandler(GameEvent.Entity_CraftInsufficient, FlashIndicator);
            self.eventCtrl.AddEventHandler(GameEvent.Action_CraftItem, PlayCraftSound);
            self.eventCtrl.RaiseEvent(Core.Events.GameEvent.Action_OpenCrafting, self.info.rtEntityId, null);
            InputPoller.AddContextFence("PlayerCraft", "3.5::Window", ActionBind.Exclusion.None);
            InputPoller.AddBinding(new ActionBind("Craft", CraftEntry, policy: ActionBind.Policy.Down),
                "PlayerCraft:CFT", "3.5::Window");
            InputPoller.AddBinding(new ActionBind("Deselect",
                DeselectDrag, ActionBind.Exclusion.None), "PlayerCraft:DS", "3.5::Window");
            InputPoller.AddBinding(new ActionBind("Select",
                Select, ActionBind.Exclusion.None, ActionBind.Policy.Down),
                "PlayerCraft:SEL", "3.5::Window");
            InputPoller.AddBinding(new ActionBind("SelectPartial", SelectPartial, policy: ActionBind.Policy.Down),  "PlayerCraft:SELP", "3.5::Window");
            InputPoller.AddBinding(new ActionBind("SelectAll", SelectAll, policy: ActionBind.Policy.Down), "PlayerCraft:SELA", "3.0::AllWindow");

            BindInventories();
            craftingMenu.SetActive(true);
            Rendering.InitializeDisplay(GridWidth);
            Refresh();
            UpdateDisplay();
        }

        public void Deactivate() {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_CraftInsufficient, FlashIndicator);
            self.eventCtrl.RemoveEventHandler(GameEvent.Action_CraftItem, PlayCraftSound);
            Request(GameEvent.Apply_ClearCrafting);
            InputPoller.RemoveContextFence("PlayerCraft", "3.5::Window");
            InputPoller.RemoveBinding("PlayerCraft:SELA", "3.0::AllWindow");

            Rendering.ReleaseDisplay();
            craftingMenu.SetActive(false);
            RecipeSearch.Deactivate();
        }

        private bool SendInteraction(PlayerInventoriesBehavior.InventoryAction action) {
            if (!Rendering.crafting.NonMatInventory.Display.GetMouseSelected(out int itemSlot)) itemSlot = -1;
            // The server chooses the material corner or item slot using its current cursor.
            Vector3[] corners = new Vector3[4];
            Rendering.crafting.display.Transform.GetWorldCorners(corners);
            int2 origin = new int2((int)corners[0].x, (int)corners[0].y);
            float2 relative = (((float3)Input.mousePosition).xy - origin) / GridSize;
            int materialSlot = -1;
            if (math.all(relative >= 0) && math.all(relative < GridWidth)) {
                int2 point = (int2)math.round(relative);
                materialSlot = point.x + point.y * AxisWidth;
            }
            if (materialSlot < 0 && itemSlot < 0) return false;

            inventories.RequestInteraction(PlayerInventoriesBehavior.InventoryKind.CraftingMaterials,
                new PlayerInventoriesBehavior.InventoryInteraction {
                    Action = action, Slot = materialSlot, AlternateSlot = itemSlot, CraftingTarget = true
                });
            return true;
        }

        private void Select(float _ = 0) {
            if (SendInteraction(PlayerInventoriesBehavior.InventoryAction.Select))
                InputPoller.SuspendKeybindPropogation("Select", ActionBind.Exclusion.ExcludeLayer);
        }

        private void DeselectDrag(float _ = 0) {
            if (SendInteraction(PlayerInventoriesBehavior.InventoryAction.DeselectDrag))
                InputPoller.SuspendKeybindPropogation("Deselect", ActionBind.Exclusion.ExcludeLayer);
        }

        private void SelectPartial(float _ = 0) {
            if (SendInteraction(PlayerInventoriesBehavior.InventoryAction.SelectPartial))
                InputPoller.SuspendKeybindPropogation("SelectPartial", ActionBind.Exclusion.ExcludeLayer);
        }

        private void SelectAll(float _ = 0) {
            inventories.SelectAll(PlayerInventoriesBehavior.InventoryKind.CraftingMaterials);
            inventories.SelectAll(PlayerInventoriesBehavior.InventoryKind.CraftingItems);
            Refresh();
        }

        // Update is called once per frame
        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Visual || !self.IsOwner
                || craftingMenu == null || !craftingMenu.activeSelf) return;

            //Crafting Point Scaling
            EvaluateInfluence((corner, influence) => {
                int index = corner.x + corner.y * AxisWidth;
                RectTransform craftingPoint = Rendering.corners[index];
                craftingPoint.transform.localScale = new Vector3(1, 1, 1) * math.lerp(1, settings.PointSizeMultiplier, influence);
            });

            UpdateDisplay();
        }

        internal void UpdateDisplay() {
            if (!Rendering.IsDirty) return;
            Rendering.IsDirty = false;
            CraftingRecipe.Ingredient[] ingredients = new CraftingRecipe.Ingredient[TotalGrids * GridCount];
            Rendering.CopyToBuffer(ingredients);
            RecipeSearch.CopyToBuffer(ingredients);
            GraphicsGeneration.SetBufferData(craftingBuffer, ingredients);
        }

        private void EvaluateInfluence(Action<int2, float> callback) {
            Vector3[] corners = new Vector3[4];
            Rendering.crafting.display.Transform.GetWorldCorners(corners);
            int2 origin = new int2((int)corners[0].x, (int)corners[0].y);
            float2 relativePos = (((float3)Input.mousePosition).xy - origin) / GridSize;
            if (math.any(relativePos < 0) || math.any(relativePos >= GridWidth))
                return;
            int2 gridPos = (int2)math.floor(relativePos);
            for (int i = 0; i < 4; i++) {
                int2 corner = gridPos + new int2(i / 2, i % 2);
                float2 L1Dist = 1 - math.abs(relativePos - corner);
                float influence = math.clamp(L1Dist.x * L1Dist.y, 0, 1);
                callback(corner, influence);
            }
        }

        private void CraftEntry(float _) {
            Request(GameEvent.Apply_Craft);
            Refresh();
        }

        public void Refresh() {
            Rendering.IsDirty = true;
            if (craftingMenu == null || !craftingMenu.activeSelf) return;
            Rendering.crafting.RefreshInventoryGrid(Rendering.MainGridMatItems);
            List<int> recipes = FindRecipes(settings.NumMaxSelections);

            for (int r = 0; r < recipes.Count; r++) {
                Rendering.selections[r].RefreshGridWithRecipe(GetRecipe(recipes[r]), GridWidth);
            }

            for (int i = 0; i < Rendering.selections.Length; i++) {
                CraftingGrid grid = Rendering.selections[i];
                if (i < recipes.Count) {
                    if (!grid.display.Object.activeSelf)
                        grid.display.Object.SetActive(true);
                } else if (i >= recipes.Count && Rendering.selections[i].display.Object.activeSelf) {
                    grid.ReleaseDisplay();
                    grid.display.Object.SetActive(false);
                }
            }
            Rendering.IsDirty = true;
        }

        private void BindInventories() {
            Rendering.MainGridMatItems = Materials;
            Rendering.crafting.NonMatInventory = Items;
        }

        private void Request(GameEvent type, object context = null) {
            var player = self;
            player.eventCtrl.RaiseEvent(type, player.info.rtEntityId, null, context);
        }

        private void FlashIndicator(object source, object target, object context) {
            if (context is not int recipeIndex) return;
            AudioManager.CreateEvent(settings.InsufficientIngredientsSound);
            CraftingRecipe recipe = GetRecipe(recipeIndex);
            int2 offset = GetNormalizationOffset();
            GetInsufficientEntries(Rendering.MainGridMatItems.Info, recipe.materials.value, AxisWidth,
            index => {
                Animator anim = Rendering.corners[index].GetComponent<Animator>();
                anim.SetTrigger("Flash");
            });
            GetInsufficientEntries(Rendering.crafting.NonMatInventory.Info, recipe.items.value, GridWidth,
            index => {
                GameObject slot = Rendering.crafting.NonMatInventory.Display.Slots[index];
                Animator anim = slot.transform.parent.GetComponent<Animator>();
                anim.SetTrigger("Flash");
            });

            void GetInsufficientEntries(IItem[] inv, List<CraftingRecipe.Ingredient> recipe, int side, Action<int> OnFindEntry) {
                for (int x = 0; x < side; x++) {
                    for (int y = 0; y < side; y++) {
                        int index = x + y * side;
                        CraftingRecipe.Ingredient ingred = recipe[index];
                        if (!TryGetPlacedSlot(index, offset, side, out index)) continue;
                        IItem placedItem = inv[index];
                        if (placedItem == null) continue;
                        if (ingred.Amount <= 0) continue;
                        float unitAmt = ((float)placedItem.AmountRaw) / placedItem.UnitSize;
                        if (unitAmt / ingred.Amount < 1) OnFindEntry.Invoke(index);
                    }
                }
            }
        }

        private void PlayCraftSound(object source, object target, object context) {
            if (lastCraftSoundFrame == Time.frameCount) return;
            lastCraftSoundFrame = Time.frameCount;
            AudioManager.CreateEvent(settings.CraftSound);
        }

        public List<int> FindRecipes(int count) {
            int2 offset = GetNormalizationOffset();
            var materials = ReadGrid(Materials.Info, AxisWidth, material: true);
            var items = ReadGrid(Items.Info, GridWidth, material: false);

            return Enumerable.Range(0, recipes.Length)
                .Select(index => (Index: index, Distance: Distance(recipes[index])))
                .Where(recipe => recipe.Distance <= settings.MaxRecipeDistance)
                .OrderBy(recipe => recipe.Distance)
                .Take(count)
                .Select(recipe => recipe.Index)
                .ToList();

            double[] ReadGrid(IItem[] grid, int side, bool material) {
                var values = new double[grid.Length];
                for (int slot = 0; slot < values.Length; slot++) {
                    if (!TryGetPlacedSlot(slot, offset, side, out int placed)) continue;
                    values[slot] = ingredientLookup.Normalize(grid[placed]?.Index ?? -1, material);
                }
                return values;
            }

            double Distance(CraftingRecipe recipe) =>
                GridDistance(recipe.materials.value, materials, material: true) +
                GridDistance(recipe.items.value, items, material: false);
        }

        private double GridDistance(List<CraftingRecipe.Ingredient> entries, double[] values, bool material) {
            double distance = 0;
            for (int i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                double representative = entry.Amount > 0 ? ingredientLookup.Normalize(entry.Index, material) : 0;
                distance += math.abs(representative - values[i]);
            }
            return distance;
        }

        public CraftingRecipe GetRecipe(int index) => recipes[index];

        public void Clear(Action<IItem> returnItem) {
            ReturnInventory(Materials);
            ReturnInventory(Items);

            void ReturnInventory(Inventory inventory) {
                for (int i = 0; i < inventory.Capacity; i++) {
                    IItem item = inventory.PeekItem(i);
                    if (item == null) continue;
                    item = (IItem)item.Clone();
                    inventory.RemoveEntry(i);
                    returnItem(item);
                }
            }
        }

        public int2 GetNormalizationOffset() {
            int2 minOffset = AxisWidth;
            for (int x = 0; x < AxisWidth; x++) {
                for (int y = 0; y < AxisWidth; y++) {
                    int index = x + y * AxisWidth;
                    if (Materials.Info[index] == null) continue;
                    minOffset = math.min(minOffset, new(x, y));
                }
            }
            for (int x = 0; x < GridWidth; x++) {
                for (int y = 0; y < GridWidth; y++) {
                    int index = x + y * GridWidth;
                    if (Items.Info[index] == null) continue;
                    minOffset = math.min(minOffset, new(x, y));
                }
            }
            return minOffset;
        }

        private static bool TryGetPlacedSlot(int slot, int2 offset, int side, out int placed) {
            int x = slot % side + offset.x;
            int y = slot / side + offset.y;
            placed = x + y * side;
            return x < side && y < side;
        }

        private bool CraftRecipe(PlayerInventoriesBehavior owner, IEventControlled ec, out int insufficientRecipe) {
            insufficientRecipe = -1;
            int2 offset = GetNormalizationOffset();

            foreach (int index in craftOrder) {
                var recipe = recipes[index];
                if (!VerifyIngredientList(Materials.Info, recipe, offset, AxisWidth, material: true, out float minMat)) continue;
                if (!VerifyIngredientList(Items.Info, recipe, offset, GridWidth, material: false, out float minItem)) continue;
                float batch = math.min(minMat, minItem);
                if (batch == float.MaxValue) continue;

                if (recipe.NoSubUnitCreation && batch < 1) {
                    if (insufficientRecipe < 0) insufficientRecipe = index;
                    continue;
                }

                ConsumeIngredientList(Materials, recipe.materials.value, offset, AxisWidth, batch);
                ConsumeIngredientList(Items, recipe.items.value, offset, GridWidth, batch);
                IItem result = recipe.ResultItem;
                int remaining = Mathf.FloorToInt(batch * recipe.result.Multiplier * result.UnitSize);
                while (remaining > 0) {
                    int amount = math.min(remaining, result.StackLimit);
                    IItem item = (IItem)result.Clone();
                    item.Create((int)recipe.result.Index, amount);
                    ec?.RaiseEvent(GameEvent.Action_CraftItem, item);
                    owner.AddItem(item);
                    remaining -= amount;
                }
                insufficientRecipe = -1;
                return true;
            }
            return false;
        }

        private static bool VerifyIngredientList(IItem[] inventory, CraftingRecipe recipe, int2 offset, int side,
            bool material, out float batch) {
            batch = float.MaxValue;
            var entries = material ? recipe.materials.value : recipe.items.value;
            for (int slot = 0; slot < entries.Count; slot++) {
                IItem placed = TryGetPlacedSlot(slot, offset, side, out int index) ? inventory[index] : null;
                var ingredient = entries[slot];
                bool occupied = placed != null && placed.AmountRaw > 0;
                if (occupied != (ingredient.Amount > 0)) return false;
                if (!occupied) continue;
                if (!recipe.Matches(material, slot, placed.Index)) return false;
                float units = (float)placed.AmountRaw / placed.UnitSize;
                batch = math.min(batch, units / ingredient.Amount);
            }
            return true;
        }

        private static void ConsumeIngredientList(IInventory inventory, List<CraftingRecipe.Ingredient> entries,
            int2 offset, int side, float batch) {
            for (int slot = 0; slot < entries.Count; slot++) {
                float amount = entries[slot].Amount;
                if (amount <= 0) continue;
                if (!TryGetPlacedSlot(slot, offset, side, out int index)) continue;
                IItem placed = inventory.PeekItem(index);
                inventory.RemoveStackableSlot(index, Mathf.CeilToInt(placed.UnitSize * batch));
            }
        }

        private void MatchRecipeInternal(int recipeIndex, int step, PlayerInventoriesBehavior owner) {
            if ((uint)recipeIndex >= recipes.Length) return;
            CraftingRecipe recipe = recipes[recipeIndex].Preview(step);
            Dictionary<int, int> Deficit = new Dictionary<int, int>();
            Dictionary<int, int> Surplus = new Dictionary<int, int>();
            Catalogue<Arterra.Data.Item.Authoring> itemInfo = Config.CURRENT.Generation.Items;

            bool alreadyMatch = true; float maxBatchPossible = float.MaxValue;
            //Twice combined capacity so we don't overflow
            uint tempCapacity = Materials.capacity + Items.capacity;
            Inventory tempInv = new Inventory(2 * (int)tempCapacity);
            int itemOffset = (int)Materials.capacity;
            Materials.CopyTo(tempInv, 0, 0);
            Items.CopyTo(tempInv, 0, itemOffset);
            Materials.Clear(); Items.Clear();
            AccumulateRequiredIngredients(recipe.materials.value, 0);
            AccumulateRequiredIngredients(recipe.items.value, itemOffset);

            //Aquire items from inventory
            foreach (int item in Deficit.Keys) {
                if (!Surplus.TryGetValue(item, out int surplus))
                    surplus = 0;

                int required = Deficit[item];
                if (alreadyMatch) required = Mathf.FloorToInt(required * maxBatchPossible);
                if (surplus > required) continue;
                surplus += owner.RemoveStackable(required - surplus, item, item => tempInv.AddStackable(item));
                Surplus[item] = surplus;
            }

            PlaceRequiredIngredients(Materials, recipe.materials.value);
            PlaceRequiredIngredients(Items, recipe.items.value);

            //Dispose of temporaryInventory
            for (int i = 0; i < tempInv.capacity; i++) {
                IItem item = tempInv.Info[i];
                if (item == null) continue;
                item = item.Clone() as IItem;
                owner.AddItem(item);
                tempInv.RemoveEntry(i);
            }

            void AccumulateRequiredIngredients(List<CraftingRecipe.Ingredient> ingList, int offset) {
                for (int i = 0; i < ingList.Count; i++) {
                    CraftingRecipe.Ingredient ing = ingList[i];
                    IItem item = tempInv.Info[offset + i];

                    //Add Surplus
                    if (item != null) {
                        if (Surplus.ContainsKey(item.Index)) {
                            Surplus[item.Index] += item.AmountRaw;
                        } else Surplus[item.Index] = item.AmountRaw;
                    }

                    if (ing.Amount <= 0)
                        alreadyMatch &= item == null;
                    else {
                        //Init so we can query valid UnitSize
                        if (item == null || item.Index != ing.Index) {
                            item = itemInfo.Retrieve(ing.Index).Item;
                            item.Create(ing.Index, 0);
                        }

                        int required = Mathf.CeilToInt(ing.Amount * item.UnitSize);
                        alreadyMatch &= item.AmountRaw >= required; //Not possible if Index != ing.Index
                        maxBatchPossible = math.min(item.StackLimit / required, maxBatchPossible);
                        if (Deficit.ContainsKey(item.Index)) Deficit[ing.Index] += required;
                        else Deficit[ing.Index] = required;
                    }
                }
            }

            void PlaceRequiredIngredients(Inventory dest, List<CraftingRecipe.Ingredient> ingList) {
                for (int i = 0; i < ingList.Count; i++) {
                    CraftingRecipe.Ingredient ing = ingList[i];
                    if (ing.Amount <= 0) continue;
                    IItem item = itemInfo.Retrieve(ing.Index).Item;
                    item.Create(ing.Index, 0);
                    float req = ing.Amount * item.UnitSize;
                    int amount = Mathf.CeilToInt(Surplus[ing.Index] * req / Deficit[ing.Index]);
                    tempInv.RemoveStackableKey(ing.Index, amount, item => {
                        if (dest.Info[i] == null) dest.AddEntry(item, i);
                        else dest.Info[i].AmountRaw += item.AmountRaw;
                    });
                }
            }
        }

        public void MatchRecipe(int recipeIndex, int step) => Request(GameEvent.Apply_MatchRecipe, (recipeIndex, step));

        public struct Display {
            public CraftingGrid crafting;
            public CraftingGrid[] selections;
            public RectTransform[] corners;
            public Inventory MainGridMatItems;
            public bool IsDirty;
            public Display(GameObject menu, int NumMaxSelections, int GridWidth, ref int GridIndex) {
                int GridCount = (GridWidth + 1) * (GridWidth + 1);
                MainGridMatItems = new Inventory(GridCount);
                MainGridMatItems.AddCallbacks(CraftingGrid.GetCraftingCxt, CraftingGrid.GetCraftingCxt);
                crafting = new CraftingGrid(menu.transform.Find("CraftingGrid").gameObject, GridWidth, GridIndex);
                GridIndex++;

                GameObject SelectionArea = menu.transform.Find("CraftingHints").GetChild(0).GetChild(0).gameObject;
                GameObject SelectionGrid = Resources.Load<GameObject>("Prefabs/GameUI/Crafting/CraftingSelection");
                selections = new CraftingGrid[NumMaxSelections];
                for (int i = 0; i < NumMaxSelections; i++) {
                    selections[i] = new(
                        GameObject.Instantiate(SelectionGrid, SelectionArea.transform),
                        GridWidth, GridIndex + i
                    );
                }
                GridIndex += NumMaxSelections;

                corners = new RectTransform[GridCount];
                IsDirty = false;
            }

            public void InitializeSelectionPts(int GridWidth, int2 GridSize) {
                int AxisWidth = GridWidth + 1;
                GameObject craftingPoint = Resources.Load<GameObject>("Prefabs/GameUI/Crafting/CraftingPoint");
                for (int i = 0; i < corners.Length; i++) {
                    corners[i] = GameObject.Instantiate(craftingPoint, crafting.display.Transform).GetComponent<RectTransform>();
                    corners[i].transform.Translate(new Vector3((i % AxisWidth) * GridSize.x, (i / AxisWidth) * GridSize.y, 0));
                }
            }

            public void CopyToBuffer(CraftingRecipe.Ingredient[] SharedData) {
                crafting.CopyToBuffer(SharedData);
                foreach (CraftingGrid g in selections) g.CopyToBuffer(SharedData);
            }

            public void InitializeDisplay(int GridWidth) {
                crafting.InitializeDisplay(GridWidth);
                foreach (CraftingGrid selection in selections) selection.InitializeDisplay(GridWidth);
            }

            public void ReleaseDisplay() {
                crafting.ReleaseDisplay();
                foreach (CraftingGrid selection in selections) selection.ReleaseDisplay();
            }
        }

        public class CraftingGrid {
            private int gridIndex;
            public Grid display;
            public CraftingRecipe.Ingredient[] GridData;
            public Inventory NonMatInventory;
            internal static ItemContext GetCraftingCxt(ItemContext cxt) => cxt.SetupScenario(null, ItemContext.Scenario.ActivePlayerCraftingGrid);
            public CraftingGrid(GameObject parent, int GridWidth, int index) {
                int AxisWidth = GridWidth + 1;
                NonMatInventory = new Inventory(GridWidth * GridWidth);
                NonMatInventory.AddCallbacks(GetCraftingCxt, GetCraftingCxt);
                GridData = new CraftingRecipe.Ingredient[AxisWidth * AxisWidth];
                display = new Grid(parent, index);
                gridIndex = index;
            }
            internal static float SmoothSplitLerp(float x, float A, float B) {
                if (x <= A) return 0.5f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x / A));
                else return 0.5f + 0.5f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((x - A) / (B - A)));
            }

            public void RefreshInventoryGrid(Inventory MatInv) {
                if (MatInv == null) return;
                for (int i = 0; i < MatInv.capacity; i++) {
                    IItem item = MatInv.Info[i];
                    GridData[i] = new CraftingRecipe.Ingredient { Index = 0, Amount = 0 };

                    if (item == null) continue;
                    Arterra.Data.Item.Authoring setting = Config.CURRENT.Generation.Items.Retrieve(item.Index);
                    if (setting is not PlaceableItem mSettings) continue;
                    IRegister matInfo = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
                    if (!matInfo.Contains(mSettings.MaterialName)) continue;
                    GridData[i].Amount = SmoothSplitLerp(item.AmountRaw, item.UnitSize, item.StackLimit);
                    GridData[i].Index = matInfo.RetrieveIndex(mSettings.MaterialName);
                }
            }

            public void RefreshGridWithRecipe(CraftingRecipe recipe, int GridWidth) {
                if (recipe == null || recipe.materials.value == null) return;
                List<CraftingRecipe.Ingredient> ingredients = recipe.materials.value;
                for (int i = 0; i < ingredients.Count(); i++) {
                    CraftingRecipe.Ingredient ing = ingredients[i];
                    GridData[i] = default;
                    if (ing.Amount <= 0) continue;

                    Arterra.Data.Item.Authoring setting = Config.CURRENT.Generation.Items.Retrieve(ing.Index);
                    IItem item = setting.Item;
                    if (setting is not PlaceableItem mSettings) continue;
                    IRegister matInfo = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
                    if (!matInfo.Contains(mSettings.MaterialName)) continue;
                    GridData[i].Amount = SmoothSplitLerp(ing.Amount * item.UnitSize, item.UnitSize, item.StackLimit);
                    GridData[i].Index = matInfo.RetrieveIndex(mSettings.MaterialName);
                }

                ingredients = recipe.items.value;
                NonMatInventory.Clear();
                for (int i = 0; i < ingredients.Count; i++) {
                    CraftingRecipe.Ingredient ing = ingredients[i];
                    if (ing.Amount <= 0) continue;
                    Arterra.Data.Item.Authoring setting = Config.CURRENT.Generation.Items.Retrieve(ing.Index);
                    IItem item = setting.Item;
                    item.Create(ing.Index, Mathf.CeilToInt(ing.Amount * item.UnitSize));
                    NonMatInventory.AddEntry(item, i);
                }

                if (NonMatInventory.Display == null) InitializeDisplay(GridWidth);
            }

            public void CopyToBuffer(CraftingRecipe.Ingredient[] SharedData) {
                GridData.CopyTo(SharedData, gridIndex * GridData.Length);
            }

            public void InitializeDisplay(int GridWidth) {
                GameObject Root = GameObject.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/Inventory/Inventory"), display.Object.transform);
                GameObject GridContent = Root.transform.GetChild(0).GetChild(0).gameObject;
                GridUIManager Display = new GridUIManager(GridContent,
                    Indicators.TransparentSlots.Get,
                    frame => {
                        ResizeSlotRect(frame, Vector2.one);
                        Indicators.TransparentSlots.Release(frame.transform.parent.gameObject);
                    },
                    (int)NonMatInventory.capacity,
                    Root,
                    Obj => {
                        GameObject frame = Obj.transform.GetChild(0).gameObject;
                        ResizeSlotRect(frame, Vector2.one * 0.75f);
                        return frame;
                    }
                );

                NonMatInventory.InitializeDisplay(Display);
                NonMatInventory.Display.Grid.cellSize = display.Transform.sizeDelta / GridWidth;
                NonMatInventory.Display.Grid.spacing = float2.zero;
                NonMatInventory.Display.ChangeAlginment(GridLayoutGroup.Corner.LowerLeft);
            }

            public void ReleaseDisplay() => NonMatInventory?.ReleaseDisplay();

            public static void ResizeSlotRect(GameObject slot, Vector2 size) {
                RectTransform tnsf = slot.GetComponent<RectTransform>();
                tnsf.anchorMin = Vector2.one * 0.5f - size / 2.0f;
                tnsf.anchorMax = Vector2.one * 0.5f + size / 2.0f;
                tnsf.offsetMin = Vector2.zero;
                tnsf.offsetMax = Vector2.zero;
            }

            public struct Grid {
                public GameObject Object;
                public RectTransform Transform;
                public Image Display;
                public Grid(GameObject obj, int gridIndex) {
                    Object = obj;
                    Transform = obj.GetComponent<RectTransform>();
                    Display = obj.GetComponent<Image>();
                    Display.color = new Color(gridIndex / 255.0f, 0, 0);
                }
            }
        }

    }
}
