using System;
using Arterra.Configuration;
using Arterra.Core.Events;
using Newtonsoft.Json;
using UnityEngine;
using Arterra.GamePlay.UI;
using Unity.Mathematics;
using System.Collections.Generic;

namespace Arterra.Data.Entity.Behavior {
    /// <summary>
    /// Root player behavior that wires player-specific behavior dependencies and
    /// handles high-level stream/death detach transitions.
    /// </summary>
    public class PlayerBehavior : SpeciesBehavior {
        /// <summary>
        /// Canonical behavior-side defaults for player entity settings.
        /// This is used to seed world options and migration bridges.
        /// </summary>
        [JsonIgnore]
        public static BehaviorEntity.AnimalSetting DefaultPlayerAnimalSetting => new() {
            profile = new EntitySetting.ProfileInfo {
                bounds = new uint3(2, 4, 2),
            },
            collider = new Arterra.GamePlay.Interaction.TerrainCollider.Settings {
                size = new float3(1f, 2f, 1f),
            },
            BehaviorList = new List<Behaviors> {
                Behaviors.Collider,
                Behaviors.MapInteraction,
                Behaviors.Indicators,
                Behaviors.Vitality,
                Behaviors.PlayerInventories,
                Behaviors.PlayerCrafting,
                Behaviors.PlayerArmor,
                Behaviors.PlayerCamera,
                Behaviors.PlayerMovement,
                Behaviors.PlayerInteraction,
                Behaviors.PlayerEffects,
                Behaviors.PlayerIdentity,
                Behaviors.PlayerStats,
                Behaviors.PlayerChat,
                Behaviors.PlayerRoot,
                Behaviors.TimedDecay,
                Behaviors.PlayerBaseLogicHandler,
                Behaviors.Modifiers,
                Behaviors.Hunger,
                Behaviors.StepSound
            },
            Settings = new List<DirtyReferenceOption<IBehaviorSetting>> {
                new() {
                    value = new MapInteractorSettings {
                        interactType = MapInteractorSettings.InteractType.Terrestrial,
                        HoldBreathTime = 10,
                        UseFallDamage = true,
                    },
                },
                new() {
                    value = new PhysicalitySetting {
                        weight = 0.5f,
                        StartHealthPercent = 1f,
                        StartHealthVariance = 0f,
                        MaxHealth = 20,
                        NaturalRegen = 0.01f,
                        InvincTime = 0.25f,
                    },
                },
                new() {
                    value = new PlayerInventorySettings(),
                },
                new() {
                    value = new TimedDecaySettings(),
                },
                new() {
                    value = new PlayerCameraSettings(),
                },
                new() {
                    value = new PlayerMovementSettings(),
                },
                new() {
                    value = new PlayerInteractionSettings(),
                },
                new() {
                    value = new PlayerEffectsSettings(),
                },
                new() {
                    value = new PlayerChatSettings(),
                },
                new() {
                    value = new HungerSettings(),
                },
                new () {
                    value = new StepSoundBehaviorSettings(),
                }
            },
        };

        /// <summary> This player instance's relation to the actual
        /// user's input and what they see. See <see cref="StreamingStatus"/> </summary>
        [JsonProperty]
        private StreamingStatus status = StreamingStatus.Activating;
        private BehaviorEntity.Animal self;

        private void RebindPlayer(object source, object target, object context) {
            if (!self.VisualActive) return;
            if (context is not bool bind) return;
            foreach (var behavior in self.Behaviors) {
                if (bind) behavior.InitializeVisual(self);
                else behavior.DisposeVisual(self);
            }
        }

        /// <summary>Declares required player behavior dependencies.</summary>
        public override void AddBehaviorDependencies(Dictionary<Behaviors, int> hierarchy) {
            hierarchy.TryAdd(Behaviors.Collider, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.MapInteraction, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.StepSound, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.Vitality, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerIdentity, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerStats, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerChat, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerInventories, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerCrafting, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerArmor, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerCamera, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerMovement, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerInteraction, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerEffects, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.TimedDecay, hierarchy.Count);
            hierarchy.TryAdd(Behaviors.PlayerBaseLogicHandler, hierarchy.Count);
        }

        /// <summary>Initializes root player behavior state for a newly created player entity.</summary>
        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 GCoord) {
            status = StreamingStatus.Live;
            this.self = self;
            self.eventCtrl.AddEventHandler(GameEvent.Entity_RebindPlayer, RebindPlayer);

        }

        /// <summary>Initializes root player behavior state for a deserialized player entity.</summary>
        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 GCoord) {
            status = StreamingStatus.Live;
            this.self = self;
            self.eventCtrl.AddEventHandler(GameEvent.Entity_RebindPlayer, RebindPlayer);


            if (self.Is(out VitalityBehavior vitality) && vitality.IsDead) {
                self.eventCtrl.RaiseEvent(GameEvent.System_Deserialize, self.info.rtEntityId, null);
                if (self.controller != null) SetLayerRecursively(self.controller.transform, LayerMask.NameToLayer("Default"));
            }
        }

        public override void InitializeVisual(BehaviorEntity.Animal self) {
            if (self.IsOwner) self.eventCtrl.AddEventHandler(GameEvent.Entity_Death, TriggerDetach);
        }

        public override void DisposeVisual(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_Death, TriggerDetach);
        }

        /// <summary>Disables root player behavior and clears active references.</summary>
        public override void Disable(BehaviorEntity.Animal self) {
            self.eventCtrl.RemoveEventHandler(GameEvent.Entity_RebindPlayer, RebindPlayer);
        }

        private void TriggerDetach(object srcId, object _trgt, object _ctx) {
            if (status == StreamingStatus.Disconnected) return;
            status = StreamingStatus.Disconnected;
            if (srcId is not Guid sourceId) return;
            if (!EntityManager.TryGetEntity(sourceId, out Entity plEnt))
                return;
            if (plEnt is not BehaviorEntity.Animal player) return;
            // Keep detached corpse/view objects on default rendering layer.
            SetLayerRecursively(player.controller.transform, LayerMask.NameToLayer("Default"));
            GameOverHandler.Activate();
        }

        private static void SetLayerRecursively(Transform obj, int layer) {
            if (obj == null) return;
            obj.gameObject.layer = layer;
            foreach (Transform child in obj) {
                SetLayerRecursively(child, layer);
            }
        }

        private enum StreamingStatus {
            Activating,
            Live,
            Disconnecting,
            Disconnected,
        }
    }
}
