using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Core.Network;
using Arterra.Data.Item;
using Arterra.Utils;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;
using EntityWrapper = Arterra.Data.Entity.Behavior.TargetPolicySettings.EntityRule;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class TrapSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Trap";

        public Option<List<BaitTrigger>> TrapTriggerEvents;
        public Optional<Priming> Prime;
        public Optional<VictimFilter> Filter;
        public TrapRegion Region = new() { HoldRadius = 1f };
        public TrapForce Force;
        [Min(0)] public int MaxVictims = 1;

        [Serializable]
        public struct BaitTrigger {
            public GameEvent EventId;
            [Range(0f, 1f)] public float Chance;
        }

        [Serializable]
        public struct Priming {
            public Optional<Bait> Bait;
        }

        [Serializable]
        public struct Bait {
            public float3 SuspendOffset;
            public Option<List<BaitTrigger>> Triggers;
        }

        [Serializable]
        public struct VictimFilter {
            public RangeSet<EntityWrapper> Policy;
            public float2 WeightRange;
        }

        [Serializable]
        public struct TrapRegion {
            [Range(0f, 1f)] public float TrapChance;
            public float3 HoldPosition;
            [Min(0f)] public float HoldRadius;
        }

        public enum HoldType { Constant, Spring }

        [Serializable]
        public struct TrapForce {
            public HoldType Type;
            [Min(0f)] public float HoldForce;
        }

        public object Clone() => MemberwiseClone();

        public void Preset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            if (Filter.Enabled)
                Filter.Value.Policy?.Construct(Config.CURRENT.Generation.Entities);
        }
    }

    public class TrapBehavior : SpeciesBehavior {
        private const string BaitEntity = "TrapBait";
        private enum State { Unprimed, Primed, Triggered }

        [JsonProperty] private NetworkVariable<State> state = new("TrapState", NetworkPermission.Server);
        [JsonProperty] private List<Guid> victims = new();
        [JsonProperty] private Guid baitId;

        private TrapSettings settings;
        private BehaviorEntity.Animal self;
        private Entity bait;
        private bool spawningBait;
        private readonly List<(GameEvent Event, RefEventHandler Handler)> trapHandlers = new();
        private readonly List<(GameEvent Event, RefEventHandler Handler)> baitHandlers = new();
        private readonly List<(Entity Victim, float DistanceSquared)> candidates = new();
        private readonly HashSet<Guid> candidateIds = new();

        private bool NeedsBait => settings.Prime.Enabled && settings.Prime.Value.Bait.Enabled;
        private float Radius => math.max(0f, settings.Region.HoldRadius);
        private float3 RegionCenter => LocalPoint(settings.Region.HoldPosition);
        private float3 BaitPosition => LocalPoint(settings.Prime.Value.Bait.Value.SuspendOffset);
        private float3 LocalPoint(float3 point) => self.position + (float3)(self.Facing * (Vector3)point);

        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) =>
            hierarchy.TryAdd(Behaviors.Vitality, hierarchy.Count);

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(TrapSettings), new TrapSettings());

        public override void Initialize(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting, float3 GCoord) =>
            Bind(owner, setting);

        public override void Deserialize(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) =>
            Bind(owner, setting);

        private void Bind(BehaviorEntity.Animal owner, BehaviorEntity.AnimalSetting setting) {
            if (!setting.Is(out settings)) throw new InvalidOperationException("TrapBehavior requires TrapSettings.");
            self = owner;
            victims ??= new List<Guid>();
            state.Register(owner);
            if (!owner.IsAuthority) return;
            if (!settings.Prime.Enabled && state.Value == State.Unprimed) {
                state.Value = State.Primed;
                owner.eventCtrl.EnqueueEvent(GameEvent.Entity_TrapPrimed, owner.info.rtEntityId, Guid.Empty);
            }
            if (settings.Prime.Enabled)
                owner.eventCtrl.AddEventHandler(GameEvent.Entity_Interact, OnInteraction);
            BindTriggers(owner, settings.TrapTriggerEvents.value, trapHandlers);
        }

        public override void Update(BehaviorEntity.Animal owner) {
            if (owner.context == BehaviorEntity.UpdateContext.Sync && owner.IsAuthority) {
                // The synchronized tick can move other entities after their parallel simulation has completed.
                UpdateTrap();
            }
        }

        private bool IsUsable => self != null && self.active &&
            (!self.Is(out IVitality vitality) || !vitality.IsDead);

        public void OnInteraction(object source, object target, object context) {
            if (!settings.Prime.Enabled || !IsUsable || victims.Count != 0) return;
            Guid userId = EntityId(target);
            if (state.Value != State.Primed) SetState(State.Primed, userId);
            if (NeedsBait && context is IItem offered) TryPlaceBait(userId, offered);
        }

        private void UpdateTrap() {
            if (!IsUsable || state.Value == State.Unprimed) return;
            if (NeedsBait) UpdateBait();

            float3 center = RegionCenter;
            float radius = Radius;

            for (int i = victims.Count - 1; i >= 0; i--) {
                Guid id = victims[i];
                if (EntityManager.TryGetEntity(id, out Entity victim) && IsEligible(victim) &&
                    HoldVictim(victim, center, radius)) continue;
                victims.RemoveAt(i);
            }

            if (settings.Region.TrapChance > 0f)
                CaptureNearby(center, radius, settings.Region.TrapChance);
        }

        private void CaptureNearby(float3 center, float radius, float chance) {
            int budget = settings.MaxVictims - victims.Count;
            if (budget <= 0) return;

            candidates.Clear();
            EntityManager.ESTree.Query(new Bounds(center, new float3(radius * 2f)), victim => {
                if (CanCapture(victim) && IsInRegion(victim.position - center, radius) && candidateIds.Add(victim.info.rtEntityId))
                    candidates.Add((victim, math.distancesq(victim.position, center)));
            });
            candidates.Sort(static (a, b) => {
                int distanceOrder = a.DistanceSquared.CompareTo(b.DistanceSquared);
                return distanceOrder != 0 ? distanceOrder : a.Victim.info.rtEntityId.CompareTo(b.Victim.info.rtEntityId);
            });

            int count = math.min(budget, candidates.Count);
            for (int i = 0; i < count; i++)
                if (Roll(chance)) Capture(candidates[i].Victim);
            candidates.Clear();
            candidateIds.Clear();
        }

        private static bool IsInRegion(float3 offset, float radius) => math.all(math.abs(offset) <= radius);

        private bool IsEligible(Entity victim) {
            if (victim == null || !victim.active || victim == self || victim.info.rtEntityId == baitId ||
                (victim.Is(out IVitality vitality) && vitality.IsDead)) return false;
            if (!settings.Filter.Enabled) return true;
            var filter = settings.Filter.Value;
            return filter.Policy != null && filter.Policy.IsAllowListed((int)victim.info.entityType, out _) &&
                victim.weight >= filter.WeightRange.x && victim.weight <= filter.WeightRange.y;
        }

        private bool CanCapture(Entity victim) => IsEligible(victim) && !victims.Contains(victim.info.rtEntityId);

        private void Capture(Entity victim) {
            victims.Add(victim.info.rtEntityId);
            if (state.Value == State.Triggered) return;
            SetState(State.Triggered, victim.info.rtEntityId);
        }

        private bool HoldVictim(Entity victim, float3 center, float radius) {
            float3 offset = victim.position - center;
            float force = math.max(0f, settings.Force.HoldForce);
            if (settings.Force.Type == TrapSettings.HoldType.Spring) {
                if (radius > 0f) victim.velocity -= offset * (force / radius * self.DeltaTime);
                return true;
            }

            if (IsInRegion(offset, radius)) return true;
            if (math.lengthsq(victim.velocity) > force * force) return false;
            victim.position = center + math.clamp(offset, -radius, radius);
            victim.velocity = float3.zero;
            return true;
        }

        private void SetState(State value, Guid participant) {
            state.Value = value;
            self.eventCtrl.RaiseEvent(value == State.Primed ? GameEvent.Entity_TrapPrimed : GameEvent.Entity_TrapTriggered,
                self.info.rtEntityId, participant);
        }

        private void BindTriggers(Entity source, List<TrapSettings.BaitTrigger> rules,
            List<(GameEvent Event, RefEventHandler Handler)> handlers) {
            if (rules == null) return;
            foreach (var rule in rules) {
                if (rule.EventId == GameEvent.None || rule.Chance <= 0f) continue;
                RefEventHandler handler = (actor, target, ctx) => {
                    Guid actorId = EntityId(actor);
                    Guid targetId = EntityId(target);
                    EntityManager.AddHandlerEvent(() => Trigger(source, rule.Chance, actorId, targetId));
                };
                handlers.Add((rule.EventId, handler));
                source.eventCtrl.AddEventHandler(rule.EventId, handler);
            }
        }

        private void Trigger(Entity source, float chance, Guid actor, Guid target) {
            if (!IsUsable || (source != self && source != bait) ||
                state.Value == State.Unprimed || victims.Count >= settings.MaxVictims || !Roll(chance)) return;
            bool actorExists = TryGetParticipant(actor, source, out Entity actorEntity);
            bool targetExists = TryGetParticipant(target, source, out Entity targetEntity);
            if (actorExists && CanCapture(actorEntity)) Capture(actorEntity);
            else if (targetExists && CanCapture(targetEntity)) Capture(targetEntity);
            else if (!actorExists && !targetExists) CaptureNearby(RegionCenter, Radius, 1f);
        }

        private bool TryGetParticipant(Guid id, Entity emitter, out Entity participant) {
            participant = null;
            return id != Guid.Empty && id != self.info.rtEntityId && id != emitter.info.rtEntityId &&
                id != baitId && EntityManager.TryGetEntity(id, out participant);
        }

        private static Guid EntityId(object value) => value switch {
            Guid id => id,
            Entity entity => entity.info.rtEntityId,
            _ => Guid.Empty,
        };

        private bool Roll(float chance) => chance >= 1f || (chance > 0f && self.random.NextFloat() < chance);

        private void TryPlaceBait(Guid userId, IItem offered) {
            int amount = offered.UnitSize;
            if (spawningBait || baitId != Guid.Empty || amount <= 0 || offered.AmountRaw < amount) return;

            var entities = Config.CURRENT.Generation.Entities;
            if (!entities.Contains(BaitEntity)) return;
            int entityIndex = entities.RetrieveIndex(BaitEntity);
            var item = (IItem)offered.Clone();
            item.AmountRaw = amount;
            Entity drop = entities.Retrieve(entityIndex).Entity;
            drop.RegisterConstructor(item);
            spawningBait = true;
            offered.AmountRaw -= amount;
            self.eventCtrl.ConsumeEvent();
            EntityManager.CreateEntity(BaitPosition, (uint)entityIndex, drop,
                cb: () => {
                    spawningBait = false;
                    if (!drop.Is<EntityItemBehavior>()) {
                        EntityManager.ReleaseEntity(drop.info.rtEntityId);
                        RefundBait(userId, item);
                        return;
                    }
                    // If the trap was removed during the spawn, the bait remains a regular drop.
                    if (!IsUsable) return;
                    baitId = drop.info.rtEntityId;
                    AttachBait(drop);
                },
                onError: error => {
                    spawningBait = false;
                    RefundBait(userId, item);
                    Debug.LogException(error);
                });
        }

        private void RefundBait(Guid userId, IItem item) {
            if (EntityManager.TryGetEntity(userId, out Entity user) && user.active)
                user.eventCtrl.EnqueueEvent(GameEvent.Entity_RecieveItem, userId, userId, item);
        }

        private void UpdateBait() {
            if (baitId == Guid.Empty) return;
            if (!EntityManager.TryGetEntity(baitId, out Entity drop) || !drop.active) {
                DetachBait();
                baitId = Guid.Empty;
                return;
            }
            if (bait != drop) AttachBait(drop);
            if (bait == null) return;
            bait.position = BaitPosition;
            bait.velocity = float3.zero;
        }

        private void AttachBait(Entity drop) {
            if (!drop.Is(out EntityItemBehavior item)) return;
            bait = drop;
            item.BlockMatchingPickup = true;
            drop.position = BaitPosition;
            drop.velocity = float3.zero;
            BindTriggers(drop, settings.Prime.Value.Bait.Value.Triggers.value, baitHandlers);
        }

        private static void UnbindTriggers(Entity source, List<(GameEvent Event, RefEventHandler Handler)> handlers) {
            foreach (var (evt, handler) in handlers)
                source.eventCtrl.RemoveEventHandler(evt, handler);
            handlers.Clear();
        }

        private void DetachBait() {
            if (bait == null) return;
            if (bait.Is(out EntityItemBehavior item)) item.BlockMatchingPickup = false;
            UnbindTriggers(bait, baitHandlers);
            bait = null;
        }

        public override void Disable(BehaviorEntity.Animal owner) {
            owner.eventCtrl.RemoveEventHandler(GameEvent.Entity_Interact, OnInteraction);
            UnbindTriggers(owner, trapHandlers);
            DetachBait();
            state.Dispose();
            self = null;
        }
    }
}
