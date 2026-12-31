using System;
using Arterra.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Arterra.Engine.Rendering {
    public static class DisplayManager {
        private const float DefaultAmbientLighting = 0.2f;
        private static readonly int MinBrightness = Shader.PropertyToID("_MinBrightness");

        [Serializable]
        public class Settings : ICloneable {
            [UISetting(Alias = "Ambient Lighting")]
            [Range(0f, 1f), UIModifiable(CallbackName = "Display:AmbientLighting")]
            public float AmbientLighting = DefaultAmbientLighting;

            [Range(0.5f, 2f), UIModifiable(CallbackName = "Display:Brightness")]
            public float Brightness = 1f;

            [UISetting(Alias = "Field of View")]
            [Range(30f, 120f), UIModifiable(CallbackName = "Display:FieldOfView")]
            public float FieldOfView = 60f;

            public object Clone() => MemberwiseClone();
        }

        private static Config config;
        private static Scene worldScene;
        private static Camera worldCamera;
        private static Volume volume;
        private static VolumeProfile profile;
        private static LiftGammaGain colorGrading;
        private static float brightness;
        private static float fieldOfView;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ResetAmbientLighting() => Shader.SetGlobalFloat(MinBrightness, DefaultAmbientLighting);

        public static void Initialize() {
            config = Config.CURRENT;
            worldScene = Core.ArterraRuntime.instance.gameObject.scene;
            worldCamera = Camera.main;
            if (worldCamera && worldCamera.gameObject.scene != worldScene) worldCamera = null;

            var settings = config.GamePlay.Display.value;
            object value = settings.AmbientLighting;
            SetAmbientLighting(ref value);
            value = settings.Brightness;
            SetBrightness(ref value);
            value = settings.FieldOfView;
            SetFieldOfView(ref value);

            config.System.AddHook("Display:AmbientLighting", SetAmbientLighting);
            config.System.AddHook("Display:Brightness", SetBrightness);
            config.System.AddHook("Display:FieldOfView", SetFieldOfView);
            RenderPipelineManager.beginCameraRendering += BindCamera;
        }

        private static void BindCamera(ScriptableRenderContext _, Camera camera) {
            if (camera == worldCamera || camera.gameObject.scene != worldScene ||
                !camera.CompareTag("MainCamera")) return;

            worldCamera = camera;
            worldCamera.fieldOfView = fieldOfView;
            ApplyBrightness();
        }

        private static void SetAmbientLighting(ref object value) {
            float ambient = Mathf.Clamp01((float)value);
            Shader.SetGlobalFloat(MinBrightness, ambient);
            value = ambient;
        }

        private static void SetBrightness(ref object value) {
            brightness = Mathf.Clamp((float)value, 0.5f, 2f);
            value = brightness;
            ApplyBrightness();
        }

        private static void ApplyBrightness() {
            if (brightness == 1f) {
                if (volume) volume.enabled = false;
                return;
            }
            if (!worldCamera) return;

            if (!volume) {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                colorGrading = profile.Add<LiftGammaGain>();
                volume = worldCamera.gameObject.AddComponent<Volume>();
                volume.enabled = false;
                volume.isGlobal = true;
                volume.profile = profile;
            }
            colorGrading.gamma.Override(new Vector4(1f, 1f, 1f, brightness - 1f));
            volume.enabled = true;
        }

        private static void SetFieldOfView(ref object value) {
            fieldOfView = Mathf.Clamp((float)value, 30f, 120f);
            if (worldCamera) worldCamera.fieldOfView = fieldOfView;
            value = fieldOfView;
        }

        public static void Release() {
            RenderPipelineManager.beginCameraRendering -= BindCamera;
            if (config) {
                config.System.RemoveHook("Display:AmbientLighting", SetAmbientLighting);
                config.System.RemoveHook("Display:Brightness", SetBrightness);
                config.System.RemoveHook("Display:FieldOfView", SetFieldOfView);
            }
            ResetAmbientLighting();
            if (volume) {
                volume.enabled = false;
                UnityEngine.Object.Destroy(volume);
            }
            UnityEngine.Object.Destroy(colorGrading);
            UnityEngine.Object.Destroy(profile);
            volume = null;
            colorGrading = null;
            profile = null;
            worldCamera = null;
            config = null;
        }
    }
}
