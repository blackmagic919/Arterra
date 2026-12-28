using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Arterra.Editor;
using Arterra.Engine.Audio;
using Arterra.Engine.Terrain;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Arterra.GamePlay.UI {
    public class MenuHandler : MonoBehaviour {
        [SerializeField] private CanvasGroup panel;
        [SerializeField] private Camera menuCamera;
        public enum MenuView { Main, Selection, Options }
        [SerializeField] private AnimationClip mainToSelection;
        [SerializeField] private AnimationClip selectionToOptions;
        [SerializeField] private AnimationClip optionsToMain;
        [SerializeField] private AnimationClip mainToOptions;
        [SerializeField] private AnimationClip enterWorld;
        [SerializeField, RegistryReference("AudioEvents")] private string cameraTransitionSound;
        private MenuView currentView;
        private static MenuHandler instance;
        private Coroutine cameraTransition;
        public static bool IsTransitioning => instance && instance.cameraTransition != null;
        public static MenuView CurrentView => instance ? instance.currentView : MenuView.Main;
        private static bool active = false;
        private void Reset() => ResolveReferences();
        private void OnValidate() => ResolveReferences();

        private void ResolveReferences() {
            if (!panel) panel = GetComponent<CanvasGroup>();
            if (!menuCamera) menuCamera = Camera.main;
        }

        private async void OnEnable() {
            ResolveReferences();
            if (!panel) panel = gameObject.AddComponent<CanvasGroup>();
            instance = this;
            currentView = MenuView.Main;
            if (menuCamera && mainToSelection) mainToSelection.SampleAnimation(menuCamera.gameObject, 0);
            active = true;
            SetVisible(panel, true);
            await EnsureWorldReadyAsync();
        }

        private void OnDisable() {
            active = false;
            if (cameraTransition != null) StopCoroutine(cameraTransition);
            cameraTransition = null;
            if (instance == this) instance = null;
        }

        // Disable menu input during loading. After an error, the next action retries initialization.
        private Task<bool> readiness;
        private Task<bool> EnsureWorldReadyAsync() {
            if (readiness == null || readiness.IsCompleted)
                readiness = WaitForWorldAsync();
            return readiness;
            
            async Task<bool> WaitForWorldAsync() {
                var controls = GetComponentsInChildren<UnityEngine.UI.Selectable>(true);
                var interactable = new bool[controls.Length];
                for (int i = 0; i < controls.Length; i++) {
                    interactable[i] = controls[i].interactable;
                    controls[i].interactable = false;
                }
                try {
                    await Core.Storage.World.EnsureInitializedAsync();
                    return this && isActiveAndEnabled;
                } catch (Exception exception) {
                    Debug.LogException(exception);
                    return false;
                } finally {
                    for (int i = 0; i < controls.Length; i++)
                        if (controls[i]) controls[i].interactable = interactable[i];
                }
            }
        }

        public static void SetVisible(CanvasGroup group, bool visible) {
            group.alpha = visible ? 1 : 0;
            group.interactable = visible;
            group.blocksRaycasts = visible;
        }

        public static void Focus(MenuView view, CanvasGroup group, Action callback = null) {
            if (!instance || !instance.menuCamera || IsTransitioning) return;
            if (instance.currentView == view) {
                instance.CompleteTransition(view);
                callback?.Invoke();
                return;
            }
            MenuView from = instance.currentView;
            AnimationClip clip;
            bool reverse = false;
            if (from == MenuView.Main && view == MenuView.Selection) clip = instance.mainToSelection;
            else if (from == MenuView.Selection && view == MenuView.Main) { clip = instance.mainToSelection; reverse = true; }
            else if (from == MenuView.Selection && view == MenuView.Options) clip = instance.selectionToOptions;
            else if (from == MenuView.Options && view == MenuView.Selection) { clip = instance.selectionToOptions; reverse = true; }
            else if (from == MenuView.Options && view == MenuView.Main) clip = instance.optionsToMain;
            else clip = instance.mainToOptions;
            instance.StartCameraAction(clip, reverse, group, () => {
                instance.currentView = view;
                instance.CompleteTransition(view);
                callback?.Invoke();
            });
        }

        private void StartCameraAction(AnimationClip clip, bool reverse, CanvasGroup group, Action callback) {
            if (!clip || !menuCamera) {
                Debug.LogError("Main menu camera action is missing. Import the Blender camera actions before playing.", this);
                return;
            }
            if (cameraTransition != null) return;
            SetInput(panel, false);
            OptionsHandler.SetInput(false);
            SelectionHandler.SetInput(false);
            AccountHandler.SetInput(false);
            AudioManager.CreateEvent(cameraTransitionSound);
            cameraTransition = StartCoroutine(MoveCamera(clip, reverse, group, callback));
        }

        private IEnumerator MoveCamera(AnimationClip clip, bool reverse, CanvasGroup group, Action callback) {
            if (group) { group.interactable = false; group.blocksRaycasts = false; }
            for (float elapsed = 0; elapsed < clip.length; elapsed += Time.unscaledDeltaTime) {
                clip.SampleAnimation(menuCamera.gameObject, reverse ? clip.length - elapsed : elapsed);
                yield return null;
            }
            clip.SampleAnimation(menuCamera.gameObject, reverse ? 0 : clip.length);
            cameraTransition = null;
            callback?.Invoke();
        }

        public static void SetInput(CanvasGroup group, bool enabled) {
            if (!group) return;
            group.interactable = enabled;
            group.blocksRaycasts = enabled;
        }

        private void CompleteTransition(MenuView view) {
            SetVisible(panel, view != MenuView.Selection);
            SetInput(panel, view == MenuView.Main);
            OptionsHandler.OnCameraArrived(view);
            SelectionHandler.OnCameraArrived(view);
            AccountHandler.SetInput(view == MenuView.Selection);
        }

        public static void EnterWorld(Action callback = null) {
            if (!instance || IsTransitioning) return;
            instance.StartCameraAction(instance.enterWorld, false, null, () => {
                SetVisible(instance.panel, false);
                OptionsHandler.Release();
                SelectionHandler.Release();
                callback?.Invoke();
            });
        }

        public static async void Activate(Action callback = null) {
            if (!instance || IsTransitioning) return;
            var owner = instance;
            await OptionsHandler.PrepareDisplayAsync(preserveExisting: true);
            await SelectionHandler.PrepareDisplayAsync(preserveExisting: true);
            if (!owner || owner != instance) return;
            active = true;
            SetVisible(owner.panel, true);
            Focus(MenuView.Main, owner.panel, callback);
        }

        public static void Deactivate(Action callback = null) {
            active = false;
            if (instance) SetInput(instance.panel, false);
            callback?.Invoke();
        }

        public void Quit() {
            if (!active || IsTransitioning) return;
            Application.Quit();
        }
        public async void Play() {
            MenuView from = currentView;
            bool CanPlay() => !IsTransitioning && currentView == from &&
                (from == MenuView.Options ? OptionsHandler.HasInput : from == MenuView.Main && active);

            if (!CanPlay() || !await EnsureWorldReadyAsync() || !CanPlay()) return;
            active = false;
            try {
                _ = Core.Storage.World.SaveOptions();
                // The enter-world clip starts at the main menu camera pose.
                if (from == MenuView.Options) Focus(MenuView.Main, panel, EnterGame);
                else EnterGame();
            } catch (Exception exception) {
                active = true;
                Debug.LogException(exception);
            }

            void EnterGame() => EnterWorld(() => {
                try { SceneManager.LoadScene("GameScene"); }
                catch (Exception exception) {
                    active = true;
                    SetVisible(panel, true);
                    Debug.LogException(exception);
                }
            });
        }
        public async void Select() {
            if (!active || IsTransitioning) return;
            if (!await EnsureWorldReadyAsync() || !active) return;
            OptionsHandler.Deactivate();
            Deactivate(() => SelectionHandler.Activate());
        }

        public async void Options() {
            if (!active || IsTransitioning) return;
            if (!await EnsureWorldReadyAsync() || !active) return;
            Deactivate(() => OptionsHandler.Activate());
        }

    }
}
