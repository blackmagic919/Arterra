using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Events;
using Arterra.Editor;
using Arterra.Engine.Audio;
using FMOD;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public class AnimalSoundBehaviorSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Animal Sounds";
        public Option<List<EventSound>> EventSounds;
        public Option<List<StateSound>> StateSounds;
        public Option<List<RepeatSound>> RepeatingSounds;
        public TriggerMode triggerMode = TriggerMode.CutOff;
        public bool AliveOnly = true;

        [JsonIgnore] [HideInInspector] [UIHidden]
        private Dictionary<GameEvent, LinkedList<SoundEffect>> _eventSounds;

        [JsonIgnore] [HideInInspector] [UIHidden]
        private Dictionary<EntitySMTasks, LinkedList<StateSound>> _stateSounds;
        
        [Serializable]
        public struct EventSound {
            public GameEvent trigger;
            public SoundEffect effect;
        }

        [Serializable]
        public struct StateSound {
            public EntitySMTasks state;
            public float frequency;
            public SoundEffect effect;
        }

        [Serializable]
        public struct SoundEffect {
            [RegistryReference("AudioEvents")]
            public string sound;
            public float chance;
        }

        [Serializable]
        public struct RepeatSound {
            public GameEvent Start;
            public GameEvent Stop;
            [RegistryReference("AudioEvents")]
            public string Sound;
            public string WeightParameter;
        }

        public enum TriggerMode {
            Await,
            Multiple,
            CutOff,
        }

        public object Clone() {
            return new AnimalSoundBehaviorSettings {
                EventSounds = EventSounds,
                StateSounds = StateSounds,
                RepeatingSounds = RepeatingSounds,
                triggerMode = triggerMode,
                AliveOnly = AliveOnly,
            };
        }

        public void Preset(uint entityType, BehaviorEntity.AnimalSetting setting) {
            _eventSounds = new Dictionary<GameEvent, LinkedList<SoundEffect>>();
            _stateSounds = new Dictionary<EntitySMTasks, LinkedList<StateSound>>();

            if (EventSounds.value != null) {
                foreach (EventSound sound in EventSounds.value) {
                    if (!_eventSounds.TryGetValue(sound.trigger, out LinkedList<SoundEffect> effects)) {
                        effects = new LinkedList<SoundEffect>();
                        _eventSounds[sound.trigger] = effects;
                    }
                    effects.AddLast(sound.effect);
                }
            }

            if (StateSounds.value != null) {
                foreach (StateSound sound in StateSounds.value) {
                    if (!_stateSounds.TryGetValue(sound.state, out LinkedList<StateSound> sounds)) {
                        sounds = new LinkedList<StateSound>();
                        _stateSounds[sound.state] = sounds;
                    }
                    sounds.AddLast(sound);
                }
            }
        }

        public IEnumerable<KeyValuePair<GameEvent, LinkedList<SoundEffect>>> GetEventSoundMap() {
            if (_eventSounds == null) yield break;
            foreach (var pair in _eventSounds)
                yield return pair;
        }

        public IEnumerable<KeyValuePair<EntitySMTasks, LinkedList<StateSound>>> GetStateSoundMap() {
            if (_stateSounds == null) yield break;
            foreach (var pair in _stateSounds)
                yield return pair;
        }

        public bool TryGetStateSound(EntitySMTasks state, out LinkedList<StateSound> sounds) {
            sounds = null;
            return _stateSounds != null && _stateSounds.TryGetValue(state, out sounds);
        }
    }

    public class AnimalSoundBehavior : SpeciesBehavior {
        [JsonIgnore] public AnimalSoundBehaviorSettings settings;

        private IVitality vit;
        private BehaviorEntity.Animal self;
        private StateMachineManagerBehavior manager;
        private readonly List<(GameEvent Event, RefEventHandler Handler)> eventHandlers = new();
        private readonly List<RepeatedPlayback> repeats = new();

        private sealed class RepeatedPlayback {
            public AnimalSoundBehaviorSettings.RepeatSound Rule;
            public FMOD.Studio.EventInstance Sound;
            public bool Active;
            public bool Pending;
        }
        private readonly Dictionary<EntitySMTasks, List<AnimalSoundBehaviorSettings.StateSound>> stateSoundRuntime = new();
        private readonly List<FMOD.Studio.EventInstance> playingSounds = new();
        private FMOD.Studio.EventInstance currentSound => playingSounds.Count == 0 ? default : playingSounds[playingSounds.Count - 1];
        private bool pendingSound;
        private float stateSoundTimer;

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) {
            hierarchy.TryAdd(typeof(AnimalSoundBehaviorSettings), new AnimalSoundBehaviorSettings());
        }

        public override void InitializeVisual(BehaviorEntity.Animal self) {
            var setting = self.settings;
            if (!setting.Is(out settings))
                throw new Exception("Entity: AnimalSoundBehavior requires AnimalSettings to have AnimalSoundBehaviorSettings");
            self.Is(out manager);
            self.Is(out vit);

            this.self = self;
            pendingSound = false;
            playingSounds.Clear();
            stateSoundTimer = self.random.NextFloat() * 1E5f;
            BuildStateRuntimeCache();
            RegisterEventHandlers();
            RegisterRepeats();
        }



        public override void Update(BehaviorEntity.Animal self) {
            if (self.context != BehaviorEntity.UpdateContext.Visual) return;
            UpdateRepeats();
            if (manager == null) return;
            stateSoundTimer += self.DeltaTime;
            if (!stateSoundRuntime.TryGetValue(manager.TaskIndex, out var stateSounds)) return;

            float previousTimer = math.max(stateSoundTimer - self.DeltaTime, 0f);
            
            foreach (AnimalSoundBehaviorSettings.StateSound sound in stateSounds) {
                float frequency = math.max(sound.frequency, 0.01f);
                float previousBucket = math.floor(previousTimer / frequency);
                float currentBucket = math.floor(stateSoundTimer / frequency);
                if (currentBucket <= previousBucket)
                    continue;

                bool started = TryPlayEffect(sound.effect);
                if (!started) continue;

                stateSoundTimer = 0;
                if (settings.triggerMode != AnimalSoundBehaviorSettings.TriggerMode.Multiple)
                    break;
            }
        }

        public override void DisposeVisual(BehaviorEntity.Animal self) {
            RemoveEventHandlers();
            ForceStopCurrentSound();
            foreach (var repeat in repeats) {
                repeat.Active = false;
                if (repeat.Sound.isValid()) AudioManager.StopEvent(repeat.Sound, false);
            }
            repeats.Clear();
            stateSoundRuntime.Clear();
            this.self = null;
            manager = null;
            pendingSound = false;
            playingSounds.Clear();
        }

        private void RegisterEventHandlers() {
            RemoveEventHandlers();
            foreach (var pair in settings.GetEventSoundMap()) {
                GameEvent evt = pair.Key;
                LinkedList<AnimalSoundBehaviorSettings.SoundEffect> effects = pair.Value;

                RefEventHandler handler = (_, _, __) => TryPlayEffects(effects);
                BindEvent(evt, handler);
            }
        }

        private void RegisterRepeats() {
            if (settings.RepeatingSounds.value == null) return;
            foreach (var rule in settings.RepeatingSounds.value) {
                if (rule.Start == GameEvent.None || rule.Stop == GameEvent.None ||
                    rule.Start == rule.Stop || string.IsNullOrEmpty(rule.Sound)) continue;
                var repeat = new RepeatedPlayback { Rule = rule };
                repeats.Add(repeat);
                BindEvent(rule.Start, (_, _, _) => repeat.Active = true);
                BindEvent(rule.Stop, (_, _, _) => repeat.Active = false);
            }
        }

        private void BindEvent(GameEvent evt, RefEventHandler handler) {
            eventHandlers.Add((evt, handler));
            self.eventCtrl.AddEventHandler(evt, handler);
        }

        private void UpdateRepeats() {
            if (settings.AliveOnly && vit?.IsDead == true) return;
            var owner = self;
            foreach (var repeat in repeats) {
                if (!repeat.Active || repeat.Pending) continue;
                if (repeat.Sound.isValid() &&
                    repeat.Sound.getPlaybackState(out var state) == RESULT.OK &&
                    state != FMOD.Studio.PLAYBACK_STATE.STOPPED) continue;

                repeat.Pending = true;
                EntityManager.AddHandlerEvent(() => {
                    repeat.Pending = false;
                    if (!repeat.Active || self != owner || !owner.active || !owner.VisualActive ||
                        (settings.AliveOnly && vit?.IsDead == true)) return;
                    repeat.Sound = Play(owner, repeat.Rule.Sound);
                    if (repeat.Sound.isValid() && !string.IsNullOrEmpty(repeat.Rule.WeightParameter)) {
                        float weight = math.clamp(1f - math.exp(-.1f * owner.weight), .001f, .999f);
                        repeat.Sound.setParameterByName(repeat.Rule.WeightParameter, weight);
                    }
                });
            }
        }

        private void BuildStateRuntimeCache() {
            stateSoundRuntime.Clear();
            foreach (var pair in settings.GetStateSoundMap()) {
                List<AnimalSoundBehaviorSettings.StateSound> runtime = new();
                foreach (AnimalSoundBehaviorSettings.StateSound sound in pair.Value) {
                    runtime.Add(sound);
                }

                stateSoundRuntime[pair.Key] = runtime;
            }
        }

        private void RemoveEventHandlers() {
            if (self == null || eventHandlers.Count == 0) {
                eventHandlers.Clear();
                return;
            }

            foreach (var pair in eventHandlers)
                self.eventCtrl.RemoveEventHandler(pair.Event, pair.Handler);

            eventHandlers.Clear();
        }

        private void TryPlayEffects(LinkedList<AnimalSoundBehaviorSettings.SoundEffect> effects) {
            if (effects == null || effects.Count == 0) return;

            for (LinkedListNode<AnimalSoundBehaviorSettings.SoundEffect> node = effects.First; node != null; node = node.Next) {
                bool started = TryPlayEffect(node.Value);
                if (started && settings.triggerMode != AnimalSoundBehaviorSettings.TriggerMode.Multiple)
                    break;
            }
        }

        private bool TryPlayEffect(AnimalSoundBehaviorSettings.SoundEffect effect) {
            if (self == null || !self.active || !self.VisualActive) return false;
            if (settings.AliveOnly && vit != null && vit.IsDead) return false;
            if (string.IsNullOrEmpty(effect.sound)) return false;

            switch (settings.triggerMode) {
                case AnimalSoundBehaviorSettings.TriggerMode.Await:
                    if (!CanStartSound()) return false;
                    break;
                case AnimalSoundBehaviorSettings.TriggerMode.CutOff:
                    if (pendingSound) return false;
                    ForceStopCurrentSound();
                    break;
                case AnimalSoundBehaviorSettings.TriggerMode.Multiple:
                default:
                    break;
            }

            float chance = math.clamp(effect.chance, 0f, 1f);
            if (chance <= 0 || self.random.NextFloat() > chance) return false;

            bool memoize = settings.triggerMode != AnimalSoundBehaviorSettings.TriggerMode.Multiple;
            if (memoize)
                pendingSound = true;

            EntityManager.AddHandlerEvent(() => {
                if (self == null || !self.active || !self.VisualActive) {
                    pendingSound = false;
                    return;
                }

                var e = Play(self, effect.sound);

                playingSounds.RemoveAll(sound => !sound.isValid());
                playingSounds.Add(e);
                if (memoize) pendingSound = false;
            });

            return true;
        }

        private static FMOD.Studio.EventInstance Play(BehaviorEntity.Animal owner, string sound) =>
            owner.controller?.gameObject != null
                ? AudioManager.CreateEventAttached(sound, owner.controller.gameObject)
                : AudioManager.CreateEvent(sound, owner.position);

        private bool CanStartSound() {
            if (pendingSound) return false;
            if (!currentSound.isValid()) return true;

            RESULT res = currentSound.getPlaybackState(out FMOD.Studio.PLAYBACK_STATE playbackState);
            if (res != RESULT.OK) return true;
            return playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPED;
        }

        private void ForceStopCurrentSound() {
            foreach (var sound in playingSounds) AudioManager.StopEvent(sound, false);
            pendingSound = false;
            playingSounds.Clear();
        }
    }
}
