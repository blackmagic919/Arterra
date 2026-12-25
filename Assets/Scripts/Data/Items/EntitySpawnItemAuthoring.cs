using System;
using Arterra.Configuration;
using Arterra.Configuration.Gameplay;
using Arterra.Core.Events;
using Arterra.Data.Entity;
using Arterra.Data.Entity.Behavior;
using Arterra.Editor;
using Arterra.GamePlay;
using Arterra.GamePlay.Interaction;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Item {
    [CreateAssetMenu(menuName = "Generation/Items/Entity Spawn")]
    public class EntitySpawnItemAuthoring : AuthoringTemplate<EntitySpawnItem> {
        public enum RayCastMode { Solid, Both }

        public RayCastMode RayCastTest;
        [RegistryReference("Entities")] public string EntityName;
    }

    public class EntitySpawnItem : IItem {
        private const string InputBinding = "ITEM:EntitySpawn:PL";
        private const string InputLayer = "5.0::GamePlay";

        public uint data;
        private GameObject display;
        private static Catalogue<Authoring> ItemInfo => Config.CURRENT.Generation.Items;
        private static Catalogue<TextureContainer> TextureAtlas => Config.CURRENT.Generation.Textures;

        [JsonIgnore] public int TexIndex => TextureAtlas.RetrieveIndex(ItemInfo.Retrieve(Index).TextureName);

        [JsonIgnore]
        public int Index {
            get => (int)(data >> 16) & 0x7FFF;
            set => data = (data & 0x0000FFFF) | (((uint)value & 0x7FFF) << 16);
        }

        [JsonIgnore]
        public int AmountRaw {
            get => (int)(data & 0xFFFF);
            set => data = (data & 0x7FFF0000) | ((uint)value & 0xFFFF);
        }

        public IRegister GetRegistry() => ItemInfo;
        public object Clone() => new EntitySpawnItem { data = data };
        public void Create(int index, int amountRaw) {
            Index = index;
            AmountRaw = amountRaw;
        }
        public void UpdateEItem() {}

        public void OnEnter(ItemContext context) {
            context.RegisterEvent(this, GameEvent.Apply_PlaceEntity, PlaceEntity);
            if (!context.IsOwner || context.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            InputPoller.AddBinding(new ActionBind("Place Entity", _ => context.RaiseEvent(GameEvent.Apply_PlaceEntity),
                ActionBind.Exclusion.ExcludeLayer), InputBinding, InputLayer);
        }

        public void OnLeave(ItemContext context) {
            context.UnregisterEvent(GameEvent.Apply_PlaceEntity);
            if (!context.IsOwner || context.scenario != ItemContext.Scenario.ActivePlayerSelected) return;
            InputPoller.RemoveBinding(InputBinding, InputLayer);
        }

        public void AttachDisplay(Transform parent, int itemInd) {
            if (display == null) {
                display = Indicators.StackableItems.Get();
                display.GetComponent<UnityEngine.UI.Image>().sprite = TextureAtlas.Retrieve(TexIndex).self;
            }
            display.transform.SetParent(parent, false);
        }

        public void ClearDisplay(Transform parent) {
            if (display == null) return;
            Indicators.StackableItems.Release(display);
            display = null;
        }

        private void PlaceEntity(ItemContext context) {
            if (!context.TryGetHolder(out BehaviorEntity.Animal player) ||
                !player.Is(out PlayerInteractionBehavior interaction) ||
                !context.TryGetInventory(out IInventory inventory) ||
                ItemInfo.Retrieve(Index) is not EntitySpawnItemAuthoring settings) return;

            var entities = Config.CURRENT.Generation.Entities;
            if (string.IsNullOrEmpty(settings.EntityName) || !entities.Contains(settings.EntityName)) return;
            bool hit = settings.RayCastTest == EntitySpawnItemAuthoring.RayCastMode.Both
                ? interaction.RayTestLiquid(out float3 point)
                : interaction.RayTestSolid(out point);
            if (!hit) return;

            uint entityIndex = (uint)entities.RetrieveIndex(settings.EntityName);
            // Recheck the slot on the entity queue before scheduling the spawn. Input can arrive twice in a tick.
            EntityManager.AddHandlerEvent(() => {
                if (!player.active || !ReferenceEquals(inventory.PeekItem(context.InvId), this) || AmountRaw <= 0) return;
                var reserved = (IItem)Clone();
                if (!context.TryRemove()) return;
                EntityManager.CreateEntity(point, entityIndex, onError: error => {
                    player.eventCtrl.EnqueueEvent(GameEvent.Entity_RecieveItem, player.info.rtEntityId, player.info.rtEntityId, reserved);
                    Debug.LogException(error);
                });
            });
        }
    }

    // Saved inventories and custom world settings can still contain the previous type names.
    public sealed class BoatItem : EntitySpawnItem {}

    public sealed class BoatItemAuthoring : EntitySpawnItemAuthoring {
        public BoatItemAuthoring() {
            EntityName = "Boat";
            RayCastTest = RayCastMode.Both;
        }
    }
}
