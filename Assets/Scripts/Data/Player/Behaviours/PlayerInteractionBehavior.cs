using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Core.Storage;
using Arterra.Data.Entity;
using ItemAuthoring = Arterra.Data.Item.Authoring;
using Arterra.Data.Material;
using Arterra.Data.Item;
using Arterra.GamePlay;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.Utils;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    /// <summary>
    /// Settings governing the player's interaction with entities and terrain,
    /// including terraforming and melee interactions.
    /// </summary>
    [Serializable]
    public class PlayerInteractionSettings : IBehaviorSetting {
        ///<summary>Name of settings object in UI generation</summary>
        [JsonIgnore] public static string Name => "Interaction";
        /// <summary>
        /// Radius, in grid space, of the spherical region modified during terrain edits.
        /// </summary>
        [UIConditional("RemoteClient:Disable")]
        public int TerraformRadius = 1;
        /// <summary>
        /// Default terraform behavior used when no material-specific tag overrides it.
        /// </summary>
        [UIConditional("RemoteClient:Disable")]
        public Option<ToolTag> DefaultTerraform;
        /// <summary>
        /// Maximum distance (in grid space) for interaction ray checks.
        /// </summary>
        [UIConditional("RemoteClient:Disable")]
        public float ReachDistance = 8f;
        /// <summary>
        /// Radius used by cylinder casts around the view ray when removing terrain.
        /// </summary>
        [UIConditional("RemoteClient:Disable")]
        public float CylinderRadius = 0.25f;
        /// <summary> Collection speed when looting dead entities. </summary>
        [UIConditional("RemoteClient:Disable")]
        public float PickupRate = 1.5f;
        [UIConditional("RemoteClient:Disable")]
        public float AttackDamage = 2f;
        [UIConditional("RemoteClient:Disable")]
        public float AttackFrequency = 0.25f;
        [UIConditional("RemoteClient:Disable")]
        public float KnockBackStrength = 10f;

        public object Clone() {
            return new PlayerInteractionSettings {
                TerraformRadius = TerraformRadius,
                DefaultTerraform = DefaultTerraform,
                ReachDistance = ReachDistance,
                CylinderRadius = CylinderRadius,
                PickupRate = PickupRate,
                AttackDamage = AttackDamage,
                AttackFrequency = AttackFrequency,
                KnockBackStrength = KnockBackStrength,
            };
        }

        public static PlayerInteractionSettings GetSingleton() {
            if (!Config.CURRENT.GamePlay.PlayerSettings.value.value.Is(out PlayerInteractionSettings interaction))
                throw new System.Exception("Expected player to have terraform settings");
            return interaction;
        }
    }

    /// <summary>
    /// Controls player interaction with world entities and map materials.
    /// </summary>
    public class PlayerInteractionBehavior : SpeciesBehavior {
        private const string InteractInput = "Interact";
        private const string InteractLayer = "4.5::Interaction";

        [JsonIgnore] public PlayerInteractionSettings settings;

        private bool hasBindings;
        private float attackCooldown;
        private BehaviorEntity.Animal self;
        private VitalityBehavior vit;
        private Modifier mod;

        private Catalogue<MaterialData> matInfo => Config.CURRENT.Generation.Materials.value.MaterialDictionary;
        private Catalogue<ItemAuthoring> itemInfo => Config.CURRENT.Generation.Items;
        private int TerraformRadius => Modifier.GetInt(mod, MSettings.TerraformRadius, settings.TerraformRadius);
        private int ReachDistance => Modifier.GetInt(mod, MSettings.ReachDistance, settings?.ReachDistance ?? 8f);
        private float CylinderRadius => Modifier.Get(mod, MSettings.CylinderRadius, settings.CylinderRadius);
        private float PickupRate => Modifier.Get(mod, MSettings.PickupRate, settings.PickupRate);
        private float AttackDamage => Modifier.GetInt(mod, MSettings.AttackDamage, settings.AttackDamage);
        private float AttackFrequency => Modifier.GetInt(mod, MSettings.AttackCooldown, settings.AttackFrequency);
        private float KnockBackStrength => Modifier.GetInt(mod, MSettings.KBStrength, settings.KnockBackStrength);

        [JsonIgnore]
        /// <summary>Current cooldown before another attack can be issued.</summary>
        public float AttackCooldown {
            get => attackCooldown;
            set => attackCooldown = math.max(value, 0);
        }

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) {
            hierarchy.TryAdd(typeof(PlayerInteractionSettings), new PlayerInteractionSettings());
        }

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            if (!setting.Is(out settings))
                throw new Exception("Entity: PlayerInteractionBehavior requires PlayerInteractionSettings");
            if (!self.Is(out mod)) mod = null;
            if (!self.Is(out vit)) vit = null;
            self.Register(this);
            attackCooldown = 0;
            this.self = self;
            BindServerEvents();
        }

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) {
            if (!setting.Is(out settings))
                throw new Exception("Entity: PlayerInteractionBehavior requires PlayerInteractionSettings");
            if (!self.Is(out mod)) mod = null;
            if (!self.Is(out vit)) vit = null;
            self.Register(this);
            this.self = self;
            BindServerEvents();
        }

        public override void InitializeVisual(BehaviorEntity.Animal self) {
            if (self.IsOwner) BindInput();
        }
        public override void DisposeVisual(BehaviorEntity.Animal self) => UnbindInput();

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_Attack, AttackEntity);
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_Interact, ApplyInteract);
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_PlaceTerrain, PlaceTerrain);
            self.eventCtrl.RemoveEventHandler(GameEvent.Apply_RemoveTerrain, RemoveTerrain);
            this.self = null;
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != (self.IsAuthority ? BehaviorEntity.UpdateContext.Sync : BehaviorEntity.UpdateContext.Visual)) return;
            attackCooldown = math.max(attackCooldown - self.DeltaTime, 0);
        }

        private void BindServerEvents() {
            if (!self.IsAuthority) return;
            self.eventCtrl.AddEventHandler(GameEvent.Apply_Attack, AttackEntity);
            self.eventCtrl.AddEventHandler(GameEvent.Apply_Interact, ApplyInteract);
            self.eventCtrl.AddEventHandler(GameEvent.Apply_PlaceTerrain, PlaceTerrain);
            self.eventCtrl.AddEventHandler(GameEvent.Apply_RemoveTerrain, RemoveTerrain);
        }

        public bool RayTestSolid<T>(T entity, float reach, out float3 hitPt) where T : Entity {
            hitPt = default;
            if (entity == null) return false;

            static uint RaySolid(int3 GCoord) {
                MapData pointInfo = CPUMapManager.SampleMap(GCoord);
                return (uint)pointInfo.viscosity;
            }

            return Terraforming.RayCastTerrain(entity.head, entity.Forward, reach, RaySolid, out hitPt);
        }

        public bool RayTestLiquid<T>(T entity, float reach, out float3 hitPt) where T : Entity {
            hitPt = default;
            if (entity == null) return false;

            static uint RayLiquid(int3 GCoord) {
                MapData pointInfo = CPUMapManager.SampleMap(GCoord);
                return (uint)Mathf.Max(pointInfo.viscosity, pointInfo.density - pointInfo.viscosity);
            }
            return Terraforming.RayCastTerrain(entity.head, entity.Forward, reach, RayLiquid, out hitPt);
        }

        public bool CylinderTestSolid<T>(T entity, float reach, float radius, out float3 hitPt) where T : Entity {
            hitPt = default;
            if (entity == null) return false;

            static uint CylinderSolid(int3 GCoord) {
                MapData pointInfo = CPUMapManager.SampleMap(GCoord);
                return (uint)pointInfo.viscosity;
            }

            if (RayTestSolid(entity, reach, out hitPt) && math.lengthsq(hitPt - entity.head) < radius * radius * 4)
                return true;
            return Terraforming.CylinderCastTerrain(entity.head + 2 * radius * entity.Forward,
                entity.Forward, radius, reach, CylinderSolid, out hitPt);
        }

        // Static facades keep existing item/UI callers decoupled from the legacy PlayerInteraction class.
        public bool RayTestSolid(out float3 hitPt) => RayTestSolid(self, ReachDistance, out hitPt);
        public bool RayTestLiquid(out float3 hitPt) => RayTestLiquid(self, ReachDistance, out hitPt);
        public bool CylinderTestSolid(out float3 hitPt) => CylinderTestSolid(self, ReachDistance, CylinderRadius, out hitPt);

        private bool RayTestSolidCurrent(out float3 hitPt) => RayTestSolid(self, ReachDistance, out hitPt);
        private bool CylinderTestSolidCurrent(out float3 hitPt) => CylinderTestSolid(self, ReachDistance, CylinderRadius, out hitPt);

        private string AttackEntityName => $"PlayerInteraction:ATK::{self.info.rtEntityId}";
        private string InteractName => $"PlayerInteraction:INT::{self.info.rtEntityId}";
        private string PlaceTerrainName => $"PlayerInteraction:PL::{self.info.rtEntityId}";
        private string RemoveTerrainName => $"PlayerInteraction:RM::{self.info.rtEntityId}";
        private string RemoveNoInteractName => $"PlayerInteraction:RMNI::{self.info.rtEntityId}";
        private void BindInput() {
            if (hasBindings) return;
            hasBindings = true;

            self.eventCtrl.AddEventHandler(GameEvent.Entity_Death, OnDeath);
            InputPoller.AddBinding(new ActionBind(InteractInput, _ => RequestInteract()), InteractName, InteractLayer);
            InputPoller.AddBinding(new ActionBind("Attack", _ =>
                self.eventCtrl.RaiseEvent(GameEvent.Apply_Attack, self.info.rtEntityId, null), policy: ActionBind.Policy.Down),
                AttackEntityName, "5.0::GamePlay");
            InputPoller.AddBinding(new ActionBind("Place", _ => self.eventCtrl.RaiseEvent(
                GameEvent.Apply_PlaceTerrain, self.info.rtEntityId, null, PlayerHandler.Inventory.SelectedIndex)), PlaceTerrainName, "5.0::GamePlay");
            InputPoller.AddBinding(new ActionBind("Remove", _ => self.eventCtrl.RaiseEvent(
                GameEvent.Apply_RemoveTerrain, self.info.rtEntityId, null, false)), RemoveTerrainName, "5.0::GamePlay");
            InputPoller.AddBinding(new ActionBind("RemoveNoInteract", _ => {
                InputPoller.SuspendKeybindPropogation("Remove", ActionBind.Exclusion.ExcludeLayerByName);
                self.eventCtrl.RaiseEvent(GameEvent.Apply_RemoveTerrain, self.info.rtEntityId, null, true);
            }, requireUnblockedKeys: true), RemoveNoInteractName, "5.0::GamePlay");
        }

        private void UnbindInput() {
            if (!hasBindings) return;
            hasBindings = false;
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Death, OnDeath);

            InputPoller.RemoveBinding(InteractName, InteractLayer);
            InputPoller.RemoveBinding(AttackEntityName, "5.0::GamePlay");
            InputPoller.RemoveBinding(PlaceTerrainName, "5.0::GamePlay");
            InputPoller.RemoveBinding(RemoveTerrainName, "5.0::GamePlay");
            InputPoller.RemoveBinding(RemoveNoInteractName, "5.0::GamePlay");
        }

        private void OnDeath(object source, object target, object context) => self.RemoveBehavior(Id);

        private void RequestInteract() {
            if (!PlayerHandler.active || PlayerHandler.Inventory is not { } inventory ||
                !TryGetInteractionTarget(out Entity target)) return;

            InputPoller.SuspendKeybindPropogation(InteractInput, ActionBind.Exclusion.ExcludeAllByName);
            InputPoller.SuspendKeybindPropogation(InteractInput, ActionBind.Exclusion.ExcludeAll);
            self.eventCtrl.RaiseServerEvent(GameEvent.Apply_Interact, self.info.rtEntityId,
                target.info.rtEntityId, inventory.SelectedIndex);
        }

        private void ApplyInteract(object source, object target, object context) {
            if (self == null || !self.IsAuthority || source is not Guid actor || actor != self.info.rtEntityId ||
                target is not Guid targetId || context is not int slot ||
                !self.Is(out PlayerInventoriesBehavior inventories) || (uint)slot >= inventories.Primary.Capacity ||
                !TryGetInteractionTarget(out Entity entity) || entity.info.rtEntityId != targetId) return;

            inventories.SelectedIndex = slot;
            EntityInteract(entity, inventories, slot);
        }

        private bool TryGetInteractionTarget(out Entity target) {
            target = null;
            if (self == null || !self.active) return false;
            float3 end = RayTestSolidCurrent(out float3 hit) ? hit : self.head + self.Forward * ReachDistance;
            return EntityManager.ESTree.FindClosestAlongRay(self.head, end, self.info.rtEntityId, out target, out _) &&
                target.active && target.Is(out IVitality _);
        }

        private void AttackEntity(object source, object target, object context) {
            if (self == null || !self.active || !PlayerHandler.active) return;
            if (attackCooldown > 0) return;
            attackCooldown = AttackFrequency;

            float3 hitPt = self.head + self.Forward * ReachDistance;
            if (RayTestSolid(self, ReachDistance, out float3 terrHit)) {
                hitPt = terrHit;
            }

            if (!EntityManager.ESTree.FindClosestAlongRay(self.head, hitPt, self.info.rtEntityId, out Entity entity, out _)) {
                return;
            }

            float3 knockback = math.normalizesafe(entity.position - self.head) * KnockBackStrength;
            float damage = AttackDamage;

            RefTuple<(float, float3)> cxt = (damage, knockback);
            self.eventCtrl.RaiseEvent(GameEvent.Entity_Attack,
                self.info.rtEntityId,
                entity.info.rtEntityId,
                cxt
            );
            (damage, knockback) = cxt.Value;
            entity.eventCtrl.EnqueueEvent(
                GameEvent.Apply_Damage,
                entity.info.rtEntityId,
                self.info.rtEntityId,
                (damage, knockback)
            );
        }

        private void PlaceTerrain(object source, object target, object context) {
            if (!PlayerHandler.active || !self.Is(out PlayerInventoriesBehavior inventories)) return;
            if (context is not int slot || (uint)slot >= inventories.Primary.Capacity) return;
            inventories.SelectedIndex = slot;

            bool rayHit = false;
            float3 hitPt = self.head + self.Forward * ReachDistance;
            if (RayTestSolidCurrent(out float3 terrHit)) {
                hitPt = terrHit;
                rayHit = true;
            }

            if (!rayHit || EntityManager.ESTree.FindClosestAlongRay(self.head, hitPt, self.info.rtEntityId, out _, out _)) return;
            if (inventories.Selected == null) return;
            ItemAuthoring selMat = itemInfo.Retrieve(inventories.Selected.Index);
            if (selMat is not PlaceableItem setting) return;
            if (!setting.IsSolid || !matInfo.Contains(setting.MaterialName)) return;

            self.eventCtrl.RaiseEvent(GameEvent.Action_PlaceTerrain, self.info.rtEntityId, null, hitPt);
            IItem item = inventories.Selected;
            int itemIndex = item.Index;
            int remaining = PlacementBudget(inventories, itemIndex);
            Terraforming.Terraform(hitPt, TerraformRadius, self,
                (_, strength, current) => ProposeAddSolid(item, current,
                    strength * settings.DefaultTerraform.value.TerraformSpeed, remaining),
                edit => CommitPlacement(edit, inventories, itemIndex, solid: true),
                edit => ReservePlacement(edit, solid: true, ref remaining));
        }

        private void RemoveTerrain(object source, object target, object context) {
            if (!PlayerHandler.active) return;
            if (!CylinderTestSolidCurrent(out float3 hitPt)) return;

            if (EntityManager.ESTree.FindClosestAlongRay(self.head, hitPt, self.info.rtEntityId, out var entity, out _)) {
                return;
            }

            self.eventCtrl.RaiseEvent(GameEvent.Action_RemoveTerrain, self.info.rtEntityId, null, hitPt);

            ToolTag GetTag(int material) => matInfo.GetMostSpecificTag(TagRegistry.Tags.BareHand, material, out object tag)
                ? (ToolTag)tag : settings.DefaultTerraform.value;
            Terraforming.Terraform(hitPt, TerraformRadius, self,
                (_, strength, current) => ProposeRemoval(current, strength * GetTag(current.material).TerraformSpeed, solid: true),
                edit => CommitRemoval(edit, solid: true, GetTag(edit.Current.material).GivesItem),
                bypassRemoval: context is true);
        }

        private bool CanPlaceSolid(IItem selected, MapData pointInfo, out int matIndex, int materialOverride = -1) {
            matIndex = 0;
            if (selected == null) return false;
            ItemAuthoring setting = itemInfo.Retrieve(selected.Index);
            if (setting is not PlaceableItem mSettings) return false;
            if (!mSettings.IsSolid || !matInfo.Contains(mSettings.MaterialName)) return false;

            int solidDensity = pointInfo.SolidDensity;
            matIndex = materialOverride >= 0 ? materialOverride : matInfo.RetrieveIndex(mSettings.MaterialName);
            if (solidDensity >= CPUMapManager.IsoValue && pointInfo.material != matIndex)
                return false;
            if (solidDensity == MapData.MaxViscosity)
                return false;
            return true;
        }

        private bool CanPlaceLiquid(IItem selected, MapData pointInfo, out int matIndex) {
            matIndex = 0;
            if (selected == null) return false;
            ItemAuthoring setting = itemInfo.Retrieve(selected.Index);
            if (setting is not PlaceableItem mSettings) return false;
            if (!mSettings.IsLiquid || !matInfo.Contains(mSettings.MaterialName)) return false;

            int liquidDensity = pointInfo.LiquidDensity;
            matIndex = matInfo.RetrieveIndex(mSettings.MaterialName);
            if (liquidDensity >= CPUMapManager.IsoValue && pointInfo.material != matIndex)
                return false;
            if (liquidDensity == MapData.MaxDensity)
                return false;
            return true;
        }

        internal MapData ProposeAddSolid(IItem item, MapData current, float strength, int available, int materialOverride = -1) {
            if (current.IsNull || available <= 0 || !CanPlaceSolid(item, current, out int material, materialOverride))
                return current;
            int delta = math.min(available, CustomUtility.GetStaggeredDelta(current.SolidDensity, strength * self.DeltaTime));
            if (delta == 0) return current;

            MapData desired = current;
            desired.density = math.min(current.density + delta, MapData.MaxDensity);
            desired.viscosity = current.SolidDensity + delta;
            if (desired.IsSolid) desired.material = material;
            return desired;
        }

        internal MapData ProposeAddLiquid(IItem item, MapData current, float strength, int available) {
            if (current.IsNull || available <= 0 || !CanPlaceLiquid(item, current, out int material)) return current;
            int delta = math.min(available, CustomUtility.GetStaggeredDelta(current.density, strength * self.DeltaTime));
            if (delta == 0) return current;

            MapData desired = current;
            desired.density += delta;
            if (desired.IsLiquid) desired.material = material;
            return desired;
        }

        internal MapData ProposeRemoval(MapData current, float strength, bool solid) {
            if (current.IsNull || strength <= 0) return current;
            int density = solid ? current.SolidDensity : current.LiquidDensity;
            int delta = CustomUtility.GetStaggeredDelta(density, -strength * self.DeltaTime);
            if (delta == 0) return current;

            MapData desired = current;
            if (solid) desired.viscosity -= delta;
            desired.density -= delta;
            return desired;
        }

        internal static int PlacementBudget(PlayerInventoriesBehavior inventories, int itemIndex) {
            int available = 0;
            foreach (IItem item in inventories.Primary.Info)
                if (item?.Index == itemIndex) available += item.AmountRaw;
            foreach (IItem item in inventories.Secondary.Info)
                if (item?.Index == itemIndex) available += item.AmountRaw;
            return available;
        }

        internal static int PlacementCost(in MaterialEdit edit, bool solid) => solid
            ? math.max(0, edit.Desired.SolidDensity - edit.Current.SolidDensity)
            : math.max(0, edit.Desired.LiquidDensity - edit.Current.LiquidDensity);

        internal static bool ReservePlacement(in MaterialEdit edit, bool solid, ref int remaining) {
            int cost = PlacementCost(edit, solid);
            if (cost <= 0 || cost > remaining) return false;
            remaining -= cost;
            return true;
        }

        internal bool CommitPlacement(in MaterialEdit edit, PlayerInventoriesBehavior inventories, int itemIndex, bool solid) {
            int cost = PlacementCost(edit, solid);
            if (cost <= 0 || cost > PlacementBudget(inventories, itemIndex) || !edit.TryWrite()) return false;
            while (cost > 0) {
                int spent = inventories.RemoveStackable(cost, itemIndex);
                if (spent == 0) break;
                cost -= spent;
            }
            edit.NotifyCommitted(self);
            return true;
        }

        internal bool CommitRemoval(in MaterialEdit edit, bool solid, bool obtainMat) {
            if (!edit.Commit(self, out IItem drop)) return false;
            if (drop != null && obtainMat && (solid ? edit.Current.IsSolid : edit.Current.IsLiquid)
                && self.Is(out PlayerInventoriesBehavior inventories))
                inventories.AddItem(drop);
            return true;
        }

        public bool HandleAddSolid(IItem item, int3 coord, float strength, out MapData pointInfo, int materialOverride = -1) {
            pointInfo = CPUMapManager.SampleMap(coord);
            if (item == null || !self.Is(out PlayerInventoriesBehavior inventories)) return false;
            int index = item.Index;
            MapData desired = ProposeAddSolid(item, pointInfo, strength, PlacementBudget(inventories, index), materialOverride);
            var edit = new MaterialEdit(coord, pointInfo, desired);
            if (!edit.PrepareSingle(self) || !CommitPlacement(edit, inventories, index, solid: true)) return false;
            pointInfo = edit.Desired;
            return true;
        }

        public bool HandleAddLiquid(IItem item, int3 coord, float strength, out MapData pointInfo) {
            pointInfo = CPUMapManager.SampleMap(coord);
            if (item == null || !self.Is(out PlayerInventoriesBehavior inventories)) return false;
            int index = item.Index;
            MapData desired = ProposeAddLiquid(item, pointInfo, strength, PlacementBudget(inventories, index));
            var edit = new MaterialEdit(coord, pointInfo, desired);
            if (!edit.PrepareSingle(self) || !CommitPlacement(edit, inventories, index, solid: false)) return false;
            pointInfo = edit.Desired;
            return true;
        }

        public bool HandleRemoveSolid(ref MapData pointInfo, int3 coord, float strength, bool obtainMat = true) =>
            HandleRemoval(ref pointInfo, coord, strength, solid: true, obtainMat);

        public bool HandleRemoveLiquid(ref MapData pointInfo, int3 coord, float strength, bool obtainMat = true) =>
            HandleRemoval(ref pointInfo, coord, strength, solid: false, obtainMat);

        private bool HandleRemoval(ref MapData pointInfo, int3 coord, float strength, bool solid, bool obtainMat) {
            var edit = new MaterialEdit(coord, pointInfo, ProposeRemoval(pointInfo, strength, solid));
            if (!edit.PrepareSingle(self) || !CommitRemoval(edit, solid, obtainMat)) return false;
            pointInfo = edit.Desired;
            return true;
        }

        private void EntityInteract(Entity target, PlayerInventoriesBehavior inventories, int slot) {
            var player = self;
            var inventory = inventories.Primary;
            IItem held = inventory.PeekItem(slot);
            EntityManager.AddHandlerEvent(() => {
                if (self != player || !player.active || !target.active || !target.Is(out IVitality vitality)) return;

                if (vitality.IsDead) {
                    if (held is { AmountRaw: > 0 } && target.Is(out EntityItemBehavior drop) &&
                        drop.BlockMatchingPickup && drop.Item?.Index == held.Index) return;
                    target.eventCtrl.RaiseEvent(GameEvent.Apply_Collect,
                        player.info.rtEntityId, target.info.rtEntityId, PickupRate * player.DeltaTime);
                    return;
                }

                if ((uint)slot >= inventory.Capacity || !ReferenceEquals(inventory.PeekItem(slot), held)) return;
                int amount = held?.AmountRaw ?? 0;
                target.eventCtrl.RaiseEvent(GameEvent.Entity_Interact, target.info.rtEntityId, player.info.rtEntityId, held);
                if (held == null || (uint)slot >= inventory.Capacity || !ReferenceEquals(inventory.PeekItem(slot), held)) return;
                if (held.AmountRaw <= 0) inventory.RemoveEntry(slot);
                else if (held.AmountRaw != amount) inventories.SetDirty(PlayerInventoriesBehavior.InventoryKind.Primary, slot);
            });
        }
    }
}
