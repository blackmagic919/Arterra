using System;
using System.Collections.Generic;

namespace Arterra.Core.Events {
    public static class GameEventBases {
        public const int Entity_Base = 0;
        public const int Item_Base = 1000;
        public const int Material_Base = 2000;
        public const int Action_Base = 3000;
        public const int System_Base = 4000;
        public const int Apply_Base = 5000;
    }

    public enum GameEvent {
        Material_InventorySlots = 6000,
        Apply_MaterialInventory = 6001,
        Apply_MaterialRecipe = 6002,
        Apply_MaterialGrind = 6003,
        Apply_CloseMaterial = 6004,
        Entity_OpenMaterial = 6005,
        None = -1, // Placeholder for no event

        General_Notifcation = -2, // General notification event

        Entity_Death = GameEventBases.Entity_Base + 0,
        //Source and Target is ACTUAL ENTITY not Id here
        Entity_Respawn = GameEventBases.Entity_Base + 1, 
        Entity_Damaged = GameEventBases.Entity_Base + 2,
        Entity_Attack = GameEventBases.Entity_Base + 3,
        Entity_RebindPlayer = GameEventBases.Entity_Base + 4,
        Entity_Mate = GameEventBases.Entity_Base + 5,
        Entity_Guided = GameEventBases.Entity_Base + 6,
        Entity_Fed = GameEventBases.Entity_Base + 7,
        Entity_HitGround = GameEventBases.Entity_Base + 8,
        Entity_FlushHealthDelta = GameEventBases.Entity_Base + 9,
        Entity_Burrow = GameEventBases.Entity_Base + 10,
        Entity_Unburrow = GameEventBases.Entity_Base + 11,
        Entity_ExertHunger = GameEventBases.Entity_Base + 12,
        Entity_FlushHungerDelta = GameEventBases.Entity_Base + 13,

        Entity_InLiquid = GameEventBases.Entity_Base + 14,
        Entity_InSolid = GameEventBases.Entity_Base + 15,
        Entity_InGas = GameEventBases.Entity_Base + 16,
        Entity_ProjectileHit = GameEventBases.Entity_Base + 17,
        Entity_Collect = GameEventBases.Entity_Base + 18,
        Entity_RemoveMaterial = GameEventBases.Entity_Base + 19,
        Entity_PlaceMaterial = GameEventBases.Entity_Base + 20,
        Entity_Interact = GameEventBases.Entity_Base + 21,
        Entity_CanMate = GameEventBases.Entity_Base + 22,
        Entity_ReadyAttack = GameEventBases.Entity_Base + 23,
        Entity_AddBehavior = GameEventBases.Entity_Base + 24,
        Entity_RemoveBehavior = GameEventBases.Entity_Base + 25,
        Entity_MergeAbsorb = GameEventBases.Entity_Base + 26,
        Entity_MergeAbsorbed = GameEventBases.Entity_Base + 27,
        Entity_AttemptMerge = GameEventBases.Entity_Base + 28,
        Entity_RecieveItem = GameEventBases.Entity_Base + 29,

        Entity_ItemHeld = GameEventBases.Entity_Base + 29,
        Entity_TouchMatSolid = GameEventBases.Entity_Base + 30,
        Entity_TouchMatLiquid = GameEventBases.Entity_Base + 31,
        Entity_CanMount = GameEventBases.Entity_Base + 33,
        Entity_AddModifier = GameEventBases.Entity_Base + 34,
        Entity_RemoveModifier = GameEventBases.Entity_Base + 35,
        Entity_SetInventorySlot = GameEventBases.Entity_Base + 36,
        Entity_CraftInsufficient = GameEventBases.Entity_Base + 37,
        Entity_PlayAttackAnimation = GameEventBases.Entity_Base + 38,
        Entity_Hit = GameEventBases.Entity_Base + 39, // Rate-limited hit feedback from Indicators.
        Entity_TrapPrimed = GameEventBases.Entity_Base + 40,
        Entity_TrapTriggered = GameEventBases.Entity_Base + 41,
        Entity_CheckDecay = GameEventBases.Entity_Base + 42,
        Entity_DropLoot = GameEventBases.Entity_Base + 43,

        
        Item_ConsumeFood = GameEventBases.Item_Base + 0,
        Item_HoldTool = GameEventBases.Item_Base + 1,
        Item_UnholdTool = GameEventBases.Item_Base + 2,
        Item_UseTool = GameEventBases.Item_Base + 3,
        Item_DrawBow = GameEventBases.Item_Base + 4,
        Item_ReleaseBow = GameEventBases.Item_Base + 5,
        Item_DrawRod = GameEventBases.Item_Base + 6,
        Item_ReleaseRod = GameEventBases.Item_Base + 7,
        Item_MutateItem = GameEventBases.Item_Base + 8,
        Item_FishingLine = GameEventBases.Item_Base + 9,


        Action_Jump = GameEventBases.Action_Base + 0,
        Action_RemoveTerrain = GameEventBases.Action_Base + 1,
        Action_PlaceTerrain = GameEventBases.Action_Base + 2,
        Action_LookGradual = GameEventBases.Action_Base + 3,
        Action_LookDirect = GameEventBases.Action_Base + 4,
        Action_MountRideable = GameEventBases.Action_Base + 5,
        Action_DismountRideable = GameEventBases.Action_Base + 6,
        Action_CraftItem = GameEventBases.Action_Base + 7,
        Action_OpenInventory = GameEventBases.Action_Base + 8,
        Action_OpenCrafting = GameEventBases.Action_Base + 9,
        Action_OpenArmor = GameEventBases.Action_Base + 10,
        Action_OpenChest = GameEventBases.Action_Base + 11,
        Action_OpenFurnace = GameEventBases.Action_Base + 12,
        Action_OpenMortar = GameEventBases.Action_Base + 13,
        Action_Mount = GameEventBases.Action_Base + 14,
        Action_Dismount = GameEventBases.Action_Base + 15,
        Action_Mounted = GameEventBases.Action_Base + 19,
        Action_Dismounted = GameEventBases.Action_Base + 16,
        Action_Run = GameEventBases.Action_Base + 17,
        Action_Walk = GameEventBases.Action_Base + 18,
        Action_FlapStarted = GameEventBases.Action_Base + 20,
        Action_FlapStopped = GameEventBases.Action_Base + 21,

        System_Deserialize = GameEventBases.System_Base + 0,

        Apply_Damage = GameEventBases.Apply_Base + 0,
        Apply_Collect = GameEventBases.Apply_Base + 1,
        Apply_EntityMate = GameEventBases.Apply_Base + 2,
        Apply_Jump = GameEventBases.Apply_Base + 3,
        Apply_ToggleFly = GameEventBases.Apply_Base + 4,
        Apply_Attack = GameEventBases.Apply_Base + 5,
        Apply_PlaceTerrain = GameEventBases.Apply_Base + 6,
        Apply_RemoveTerrain = GameEventBases.Apply_Base + 7,
        Apply_ConsumeItem = GameEventBases.Apply_Base + 8,
        Apply_PlaceEntity = GameEventBases.Apply_Base + 9,
        Apply_EmptyBucket = GameEventBases.Apply_Base + 10,
        Apply_FillBucket = GameEventBases.Apply_Base + 11,
        Apply_ToolRemove = GameEventBases.Apply_Base + 12,
        Apply_ConvertMaterial = GameEventBases.Apply_Base + 13,
        Apply_ConvertToolMaterial = GameEventBases.Apply_Base + 14,
        Apply_WeaponAttack = GameEventBases.Apply_Base + 15,
        Apply_DrawBow = GameEventBases.Apply_Base + 16,
        Apply_ReleaseBow = GameEventBases.Apply_Base + 17,
        Apply_CancelBow = GameEventBases.Apply_Base + 18,
        Apply_PenAdd = GameEventBases.Apply_Base + 19,
        Apply_PenRemove = GameEventBases.Apply_Base + 20,
        Apply_PlaceStructure = GameEventBases.Apply_Base + 21,
        Apply_DrawRod = GameEventBases.Apply_Base + 22,
        Apply_CastRod = GameEventBases.Apply_Base + 23,
        Apply_ReelRod = GameEventBases.Apply_Base + 24,
        Apply_ReleaseRod = GameEventBases.Apply_Base + 25,
        Apply_CancelRod = GameEventBases.Apply_Base + 26,
        Apply_DropItem = GameEventBases.Apply_Base + 27,
        Apply_InventoryInteraction = GameEventBases.Apply_Base + 28,
        Apply_Craft = GameEventBases.Apply_Base + 29,
        Apply_MatchRecipe = GameEventBases.Apply_Base + 30,
        Apply_ClearCrafting = GameEventBases.Apply_Base + 31,
        Apply_Interact = GameEventBases.Apply_Base + 32,


    }

    public enum EventHandlePriority {
        OverridePrimier = 0,
        CommutativePrimier = 1,
        Commutative1 = 1000,
        Override2 = 1001,
        Commutative2 = 2000,
        Override3 = 2001,
        Commutative3 = 3000,
        Override4 = 3001,
        Commutative4 = 4000,
        Override5 = 4001,
        Commutative5 = 5000,
        CommutativeFinal = 10000,
        OverrideFinal = 10001,
    }

    //This is the visual layer, in the future this information would need to be
    //sent over to the server so other clients can see your animations
    public interface IEventControlled {
        public void AddEventHandler<T>(GameEvent type, RefEventHandler handler) => Events.AddEventHandler(type, handler);
        public void RemoveEventHandler<T>(GameEvent type, RefEventHandler handler) => Events.RemoveEventHandler(type, handler);
        public void AddContextlessEventHandler<T>(GameEvent type, Action<object, object> handler) => Events.AddContextlessEventHandler(type, handler);
        public void RaiseEvent<T>(GameEvent type, object target, ref T ctx) => Events.RaiseEvent(type, ActorId, target, ctx);
        public void RaiseEvent(GameEvent type, object target) => Events.RaiseEvent(type, ActorId, target);
        public Guid ActorId { get; }
        public EventControl Events {get;}
    }

    /// <summary> A generic event context wrapper </summary>
    /// <typeparam name="T"> The type of data contained in the context. 
    /// If there're multiple data in the context, first wrap them in a tuple or a custom struct. </typeparam>
    public sealed class RefTuple<TTuple> where TTuple : struct {
        public TTuple Value;

        public RefTuple(TTuple value) {
            Value = value;
        }

        public static implicit operator RefTuple<TTuple>(TTuple value)
            => new RefTuple<TTuple>(value);

        public static implicit operator TTuple(RefTuple<TTuple> wrapper)
            => wrapper.Value;
        
    }

    public delegate void RefEventHandler(object actor, object target, object cxt);

    // Event control class implement a common control using EventHandlerList
    public class EventControl {
        protected Dictionary<int, LinkedList<(int, RefEventHandler)>> events = new Dictionary<int, LinkedList<(int, RefEventHandler)>>();
        protected bool isConsumed = false;

        public virtual void ConsumeEvent() => isConsumed = true;

        // Methods to add, remove, and raise events
        public virtual void AddEventHandler(GameEvent type, RefEventHandler handler, EventHandlePriority priority = EventHandlePriority.Commutative3) {
            int eventKey = (int)type;
            if (!events.TryGetValue(eventKey, out var handlers)) {
                handlers = new LinkedList<(int, RefEventHandler)>();
                events[eventKey] = handlers;
            }

            int priorityValue = (int)priority;
            var node = handlers.First;
            while (node != null && node.Value.Item1 <= priorityValue) {
                node = node.Next;
            }

            var entry = (priorityValue, handler);
            if (node == null) handlers.AddLast(entry);
            else handlers.AddBefore(node, entry);
        }
        
        public virtual void RemoveEventHandler(GameEvent type, RefEventHandler handler) {
            int eventKey = (int)type;
            if (!events.TryGetValue(eventKey, out var handlers)) {
                return;
            }

            var node = handlers.First;
            while (node != null) {
                if (Delegate.Equals(node.Value.Item2, handler)) {
                    handlers.Remove(node);
                    break;
                }
                node = node.Next;
            }

            if (handlers.Count == 0) events.Remove(eventKey);
        }

        public virtual void RemoveEventHandler(GameEvent type) {
            events.Remove((int)type);
        }

        /// <summary>
        /// Adds an event handler for the specified GameEvent without context parameter.
        /// </summary>
        /// <param name="evt"></param>
        /// <param name="handler"></param>
        /// <param name="priority"></param>
        /// <returns> The lambda wrapper created so handler may use to remove </returns>/// 
        public RefEventHandler AddContextlessEventHandler(GameEvent evt, Action<object, object> handler, EventHandlePriority priority = EventHandlePriority.Commutative3)
        {
            RefEventHandler lambda = (object actor, object target, object ctx) => {
                handler(actor, target);
            };
            AddEventHandler(evt, lambda, priority);
            return lambda;
        }            

        public virtual void RaiseEvent(GameEvent type, object actor, object target, object ctx = null) {
            // this  could be entity / player/ item.... 
            // Eventqueu.
            if (!events.TryGetValue((int)type, out var handlers))
                return;
            
            bool prevConsumed = isConsumed;
            isConsumed = false;

            try {
                var node = handlers.First;
                while (node != null) {
                    var next = node.Next;
                    node.Value.Item2?.Invoke(actor, target, ctx);
                    if (isConsumed) break;
                    node = next;
                }
            } finally { isConsumed = prevConsumed; }
        }

        /// <summary> Cache the event callback to avoid repeated dictionary lookups. </summary>
        public virtual Action<object, object, object> GetRaiseEventAction(GameEvent type) {
            if (!events.TryGetValue((int)type, out var handlers))
                return null;
            return (actor, target, ctx) => {
                bool prevConsumed = isConsumed;
                isConsumed = false;

                try {
                    var node = handlers.First;
                    while (node != null) {
                        var next = node.Next;
                        node.Value.Item2?.Invoke(actor, target, ctx);
                        if (isConsumed) break;
                        node = next;
                    }
                } finally { isConsumed = prevConsumed; }
            };
        }
    }

}
