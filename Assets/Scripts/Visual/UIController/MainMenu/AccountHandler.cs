using System;
using System.Threading;
using TMPro;
using Arterra.Core.Network;
using UnityEngine;
using static Arterra.Core.Storage.World;
using Arterra.Core.Network.Authentication;

namespace Arterra.GamePlay.UI {
    public class AccountHandler : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField] private CanvasGroup panel;
        [SerializeField] private CanvasGroup galaxySelection;
        [SerializeField] private CanvasGroup providerSelection;
        [SerializeField] private TMP_Text accountName;
        [SerializeField] private TMP_Text accountId;
        private static readonly int Direction = Animator.StringToHash("Direction");
        private static readonly int AccountInfo = Animator.StringToHash("Base Layer.AccountInfo");
        private static AccountHandler instance;
        private CancellationTokenSource signIn;
        private bool expanded;
        private float direction;

        private void OnEnable() {
            instance = this;
            expanded = false;
            direction = 0;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            animator.SetFloat(Direction, 0);
            animator.Play(AccountInfo, 0, 0);
            animator.Update(0);
            SetInput(MenuHandler.CurrentView == MenuHandler.MenuView.Selection && !MenuHandler.IsTransitioning);
            UpdateGroups();
            ClientAuthentication.Changed += RefreshIdentity;
            RefreshIdentity();
        }

        private async void Start() {
            try {
                await EnsureInitializedAsync();
                if (this && isActiveAndEnabled) await ClientAuthentication.RestoreAccountAsync(NetworkManager.Service);
            } catch (Exception error) {
                Debug.LogWarning($"Could not restore the account panel ({error.GetType().Name}).", this);
            }
        }

        private void OnDisable() {
            signIn?.Cancel();
            ClientAuthentication.Changed -= RefreshIdentity;
            if (instance == this) instance = null;
        }

        private void LateUpdate() {
            if (direction == 0) return;
            float time = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
            if ((direction > 0 && time < 1) || (direction < 0 && time > 0)) return;
            direction = 0;
            animator.SetFloat(Direction, 0);
            animator.Play(AccountInfo, 0, expanded ? 1 : 0);
            animator.Update(0);
        }

        public void ToggleAccountInfo() {
            if (MenuHandler.IsTransitioning || !panel.interactable) return;
            float time = Mathf.Clamp01(animator.GetCurrentAnimatorStateInfo(0).normalizedTime);
            expanded = !expanded;
            direction = expanded ? 1 : -1;
            animator.Play(AccountInfo, 0, time);
            animator.SetFloat(Direction, direction);
            UpdateGroups();
            RefreshIdentity();
        }

        public static void SetInput(bool enabled) {
            if (instance) MenuHandler.SetInput(instance.panel, enabled);
        }

        private void UpdateGroups() {
            MenuHandler.SetInput(galaxySelection, !expanded && signIn == null);
            MenuHandler.SetInput(providerSelection, expanded && signIn == null);
        }

        public void SelectPrivateWorlds() => SelectGalaxy(GalaxyType.Local);
        public void SelectPersonalRealms() => SelectGalaxy(GalaxyType.DirectWAN);
        public void SelectNexusRealms() => SelectGalaxy(GalaxyType.DedicatedServer);

        private void SelectGalaxy(GalaxyType galaxy) {
            if (!panel.interactable || expanded || signIn != null || MenuHandler.IsTransitioning) return;
            SelectionHandler.SwitchGalaxy(galaxy);
        }

        public void SignInWithUnity() => SignIn("unity");
        public void SignInWithGoogle() => SignIn("google");

        private async void SignIn(string provider) {
            if (signIn != null || !panel.interactable || MenuHandler.IsTransitioning) return;
            var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            signIn = request;
            UpdateGroups();
            try {
                await ClientAuthentication.SignInAsync(NetworkManager.Service, provider, request.Token);
                if (!this || !isActiveAndEnabled || request.IsCancellationRequested) return;
                RefreshIdentity();
            } catch (OperationCanceledException) when (request.IsCancellationRequested) {
            } catch (Exception error) {
                if (this && isActiveAndEnabled) {
                    Notify(error is InvalidOperationException ? error.Message : "Could not sign in. Please try again.");
                    string detail = error is InvalidOperationException ? error.Message : error.GetType().Name;
                    Debug.LogWarning($"Account sign-in failed: {detail}", this);
                }
            } finally {
                if (signIn == request) {
                    signIn = null;
                    if (this && isActiveAndEnabled) UpdateGroups();
                }
                request.Dispose();
            }
        }

        private void RefreshIdentity() {
            accountName.text = ClientAuthentication.DisplayName ?? (ClientAuthentication.Provider == "anonymous" ? "Anonymous" : "Player");
            accountId.text = ClientAuthentication.UserId?.ToString("D") ?? ClientAuthentication.LocalAccount.Id;
        }

        private void Notify(string message) {
            if (PopupHandler.Instance) PopupHandler.Instance.CreatePopup(new PopupHandler.TextPopupConfig {
                Text = message,
                AcknowledgeTime = 8
            });
        }
    }
}
