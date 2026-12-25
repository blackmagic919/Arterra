using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Data.Item;
using Arterra.Editor;
using Arterra.Utils;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class LootSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Loot";
        public Option<List<LootInfo>> LootTable;

        public object Clone() => MemberwiseClone();

        public List<IItem> CreateLoot(Modifier mod, ref Unity.Mathematics.Random random) {
            List<IItem> loot = new();
            if (LootTable.value == null || LootTable.value.Count == 0) return loot;
            Catalogue<Item.Authoring> registry = Config.CURRENT.Generation.Items;
            foreach (LootInfo drop in LootTable.value) {
                float mean = Modifier.Get(mod, MSettings.DropAmount, drop.DropAmount);
                float amount = math.max((float)CustomUtility.Sample(ref random, mean, drop.DropStdDev * drop.DropStdDev), 0);
                if (string.IsNullOrEmpty(drop.ItemName) || !registry.Contains(drop.ItemName)) continue;
                int index = registry.RetrieveIndex(drop.ItemName);
                IItem item = registry.Retrieve(index).Item;
                amount *= item.UnitSize;
                int remaining = (int)math.floor(amount) + (random.NextFloat() < math.frac(amount) ? 1 : 0);
                while (remaining > 0) {
                    IItem stack = (IItem)item.Clone();
                    int count = math.min(remaining, item.StackLimit);
                    stack.Create(index, count);
                    loot.Add(stack);
                    remaining -= count;
                }
            }
            //Randomize order
            for (int i = loot.Count - 1; i > 0; i--) {
                int index = random.NextInt(i + 1);
                (loot[i], loot[index]) = (loot[index], loot[i]);
            }
            return loot;
        }
        [Serializable]
        public struct LootInfo {
            [RegistryReference("Items")]
            public string ItemName;
            //The total unit amount available from the corpse.
            public float DropAmount;
            public float DropStdDev;
        }
    }

    public sealed class LootBehavior : SpeciesBehavior {
        [JsonProperty] private List<IItem> loot;
        private LootSettings settings;
        private BehaviorEntity.Animal self;
        private Modifier mod;

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(LootSettings), new LootSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) =>
            Bind(self, setting);

        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) =>
            Bind(self, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings)) throw new InvalidOperationException("Loot requires LootSettings.");
            owner.Is(out mod);
            self = owner;
            if (!owner.IsAuthority) return;

            owner.eventCtrl.AddEventHandler(GameEvent.Entity_Death, OnDeath);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_Collect, OnCollect);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_CheckDecay, OnCheckDecay);
            owner.eventCtrl.AddEventHandler(GameEvent.Entity_DropLoot, OnDrop);
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (loot != null && self.context == BehaviorEntity.UpdateContext.Simulation &&
                self.Is(out IVitality life) && !life.IsDead) loot = null;
        }

        private List<IItem> GetLoot() => loot ??= settings.CreateLoot(mod, ref self.random);

        private void OnDeath(object source, object target, object context) => GetLoot();

        private void OnCollect(object source, object target, object context) {
            if (context is not float amount || amount <= 0 || target is not Guid id ||
                !EntityManager.TryGetEntity(id, out Entity receiver) || !receiver.active) return;

            var remaining = GetLoot();
            if (remaining.Count == 0) return;
            var item = remaining[0];
            float units = amount * item.UnitSize;
            int count = math.min(item.AmountRaw, (int)math.floor(units) +
                (self.random.NextFloat() < math.frac(units) ? 1 : 0));
            if (count <= 0) return;

            var collected = (IItem)item.Clone();
            collected.AmountRaw = count;
            item.AmountRaw -= count;
            if (item.AmountRaw == 0) remaining.RemoveAt(0);
            receiver.eventCtrl.EnqueueEvent(GameEvent.Entity_RecieveItem, source, target, collected);
        }

        private void OnCheckDecay(object source, object target, object context) {
            if (context is RefTuple<(bool CanRelease, bool Depleted)> check &&
                settings.LootTable.value is { Count: > 0 } && loot is { Count: 0 }) check.Value.Depleted = true;
        }

        private void OnDrop(object source, object target, object context) {
            var entities = Config.CURRENT.Generation.Entities;
            if (context is not string name || string.IsNullOrEmpty(name) || !entities.Contains(name)) return;
            uint type = (uint)entities.RetrieveIndex(name);
            var remaining = GetLoot();
            foreach (var item in remaining) {
                Entity drop = entities.Retrieve((int)type).Entity;
                drop.RegisterConstructor(item);
                EntityManager.CreateEntity(self.position, type, drop);
            }
            remaining.Clear();
        }

        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Death, OnDeath);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Collect, OnCollect);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_CheckDecay, OnCheckDecay);
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_DropLoot, OnDrop);
            this.self = null;
        }
    }
}
