using UnityEngine;
using FMODUnity;
using FMOD.Studio;
using System;
using Unity.Mathematics;
using Arterra.Core.Storage;
using Arterra.Configuration;
using Arterra.Editor;

namespace Arterra.Engine.Audio {
    [Serializable]
    public class Settings : ICloneable{
        [Range(0, 1)][UIModifiable(CallbackName = "Audio:MasterVolume")]
        public float MasterVolume = 1;
        [Range(0, 1)][UIModifiable(CallbackName = "Audio:MusicVolume")]
        public float MusicVolume = 0.3f; 
        [Range(0, 1)][UIModifiable(CallbackName = "Audio:SFXVolume")]
        public float SFXVolume = 1;
        public object Clone() {
            return new Settings {
                MasterVolume = MasterVolume,
                MusicVolume = MusicVolume,
                SFXVolume = SFXVolume,
            };
        }
    }
    public class AudioManager : MonoBehaviour {
        [Serializable]
        public struct AudioSystemSettings {
            public Registry<EventReference> AudioEvents;
            [RegistryReference("AudioEvents")]
            public string UIClick;
        }

        public static AudioManager Instance;
        [SerializeField]
        private EventReference AmbienceMusicEvent;
        private Settings settings => Config.CURRENT.GamePlay.Audio.value;

        private EventInstance ambience;
        private Bus sfxBus;
        private Bus masterBus;
        private Bus musicBus;

        void Awake() {
            if (Instance == null) {
                Instance = this;
                DontDestroyOnLoad(gameObject);
            } else {
                Destroy(gameObject);
            }
        }


        void Start() {
            ambience = RuntimeManager.CreateInstance(AmbienceMusicEvent);
            ambience.start();
        }

        void OnDestroy() {
            ambience.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
            ambience.release();
        }

        public void Initialize() {
            masterBus = RuntimeManager.GetBus("bus:/");
            musicBus = RuntimeManager.GetBus("bus:/Music");
            sfxBus = RuntimeManager.GetBus("bus:/SFX");
            masterBus.setVolume(settings.MasterVolume);
            musicBus.setVolume(settings.MusicVolume);
            sfxBus.setVolume(settings.SFXVolume);
            Config.CURRENT.System.AddHook("Audio:MasterVolume", OnMasterVolumeChanged);
            Config.CURRENT.System.AddHook("Audio:MusicVolume", OnMusicVolumeChanged);
            Config.CURRENT.System.AddHook("Audio:SFXVolume", OnSFXVolumeChanged);
            UpdateAmbience(0);
        }

        private void OnMasterVolumeChanged(ref object volume) {
            if (volume is not float audioVolume)
                throw new Exception("Audio: On Change Volume expected callback to be of type float");
            masterBus.setVolume(audioVolume);
        }
        private void OnMusicVolumeChanged(ref object volume) {
            if (volume is not float audioVolume)
                throw new Exception("Audio: On Change Volume expected callback to be of type float");
            musicBus.setVolume(audioVolume);
        }
        private void OnSFXVolumeChanged(ref object volume) {
            if (volume is not float audioVolume)
                throw new Exception("Audio: On Change Volume expected callback to be of type float");
            sfxBus.setVolume(audioVolume);
        }

        public void Release() {
            sfxBus.stopAllEvents(FMOD.Studio.STOP_MODE.IMMEDIATE);
            UpdateAmbience(0);
        }

        private static EventReference ResolveEvent(string eventName) {
            var events = Config.CURRENT.System.AudioSystem.value.AudioEvents;
            return !string.IsNullOrEmpty(eventName) && events.Contains(eventName)
                ? events.Retrieve(eventName) : default;
        }

        public static EventInstance CreateEvent(string eventName, Vector3 pos = default) {
            var reference = ResolveEvent(eventName);
            if (reference.IsNull) return default;
            EventInstance inst = RuntimeManager.CreateInstance(reference);
            float3 positionWS = CPUMapManager.GSToWS(pos);
            inst.set3DAttributes(RuntimeUtils.To3DAttributes(positionWS));
            inst.start();
            inst.release();
            return inst;
        }

        public static EventInstance CreateEventAttached(string eventName, GameObject obj) {
            var reference = ResolveEvent(eventName);
            if (reference.IsNull) return default;

            EventInstance inst = RuntimeManager.CreateInstance(reference);
            RuntimeManager.AttachInstanceToGameObject(inst, obj);

            inst.start();
            inst.release();
            return inst;
        }

        public static void StopEvent(EventInstance inst, bool allowFadeOut = true) {
            if (!inst.isValid())
                return;

            inst.stop(allowFadeOut
                ? FMOD.Studio.STOP_MODE.ALLOWFADEOUT
                : FMOD.Studio.STOP_MODE.IMMEDIATE);

            inst.release();
        }


        public void UpdateAmbience(float gameState) => ambience.setParameterByName("Game State", gameState);
    }
}
