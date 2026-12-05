using System;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Network;
using Arterra.Core.Network.Authentication;
using Arterra.Core.Storage;
using Arterra.GamePlay;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using LiteNetLib;
using Newtonsoft.Json;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arterra.Data.Entity.Behavior {
    [Serializable]
    public sealed class PlayerChatSettings : IBehaviorSetting {
        [JsonIgnore] public static string Name => "Chat";
        public bool HideChat;
        [Min(0)] public float ChatRefreshLength = 8;
        [UISetting(Message = "Use -1 to retain all messages.")]
        [Min(-1)] public int RetentionLength = -1;
        [UIConditional("RemoteClient:Disable")]
        public bool ReplayForNewConnections;

        public object Clone() => MemberwiseClone();
    }

    public sealed class PlayerChatBehavior : SpeciesBehavior {
        private const string ChatBinding = "Toggle Chat";
        private const string ChatLayer = "3.5::Window";
        private const string TypingLayer = "1.5::ChatInput";
        private const string ChatInput = "PlayerChat:Input";
        private const string ChatToggle = "PlayerChat:Toggle";
        private const int MaxMessageLength = 512;

        // Transport stream callbacks and the UI both run on Unity's main thread.
        private static readonly Queue<ChatMessage> serverHistory = new();
        private static readonly HashSet<int> initializedConnections = new();
        private static readonly Queue<ChatMessage> localHistory = new();
        private static float lastMessageTime = float.NegativeInfinity;
        private static bool IsLocalWorld => World.GALAXY_TYPE == World.GalaxyType.Local;
        private static bool CanChat => TransportManager.Instance.IsRunning || IsLocalWorld;
        private static readonly PlayerChatSettings defaultSettings = new();
        private static PlayerChatSettings Settings {
            get {
                // The settings UI can replace an entry while the player is active.
                var entries = Config.CURRENT.GamePlay.PlayerSettings.Value?.Settings.Value;
                if (entries != null)
                    foreach (var entry in entries)
                        if (entry.Value is PlayerChatSettings settings) return settings;
                return defaultSettings;
            }
        }

        private BehaviorEntity.Animal self;
        private NetEventStream<Submission> ingress;
        private DeliveryStream egress;
        private NetPeer[] remoteRecipient;
        private GameObject panel, messagePrefab;
        private TMP_InputField input;
        private ScrollRect scroll;
        private readonly Queue<GameObject> rows = new();
        private bool typing, scrollToBottom, hasCursorOverride;
        private int inputChangedFrame = -1;

        static PlayerChatBehavior() => TransportManager.Instance.Stopped += ResetSession;

        public override void AddSettingsDependencies(Dictionary<Type, IBehaviorSetting> hierarchy) =>
            hierarchy.TryAdd(typeof(PlayerChatSettings), new PlayerChatSettings());

        public override void Initialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, float3 coord) => Bind(self);
        public override void Deserialize(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting, ref int3 coord) => Bind(self);

        private void Bind(BehaviorEntity.Animal player) {
            self = player;
            if (self.IsOwner || (self.IsAuthority && GetJoinIndex(self) > 0)) RegisterStreams();
        }

        private void RegisterStreams() {
            if (ingress != null) return;
            egress = new DeliveryStream(Receive, Replay);
            egress.Register(self);
            ingress = new NetEventStream<Submission>("PlayerChat.Submit",
                NetworkPermission.Owner, NetworkPermission.Server, Publish);
            ingress.Register(self);
        }

        private static void ResetSession(Exception _) {
            serverHistory.Clear();
            initializedConnections.Clear();
            localHistory.Clear();
            lastMessageTime = float.NegativeInfinity;
        }

        private static int GetJoinIndex(BehaviorEntity.Animal player) {
            if (player.IsOwner) return PlayerConnection.HostJoinIndex;
            foreach (var entry in PlayerHandler.Players)
                if (ReferenceEquals(entry.Value, player)) return PlayerConnection.GetJoinIndex(entry.Key);
            return 0;
        }

        private static BehaviorEntity.Animal FindPlayer(int joinIndex) {
            if (joinIndex == PlayerConnection.HostJoinIndex) return PlayerHandler.data;
            foreach (var entry in PlayerHandler.Players)
                if (PlayerConnection.GetJoinIndex(entry.Key) == joinIndex) return entry.Value;
            return null;
        }

        private static string DisplayName(BehaviorEntity.Animal player, int joinIndex) =>
            player.Is(out PlayerIdentityBehavior identity) && !string.IsNullOrWhiteSpace(identity.Profile?.DisplayName)
                ? identity.Profile.DisplayName : $"Guest {joinIndex}";

        private void Publish(Submission submission) {
            if (!self.IsAuthority || !self.active) return;
            bool online = TransportManager.Instance.IsRunning;
            if (!online && (!self.IsOwner || !IsLocalWorld || submission.Recipient != 0)) return;
            string text = submission.Text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > MaxMessageLength || submission.Recipient < 0) return;
            int sender = GetJoinIndex(self);
            if (sender == 0) return;

            var recipient = submission.Recipient == 0 ? null : FindPlayer(submission.Recipient);
            if (submission.Recipient != 0 && (recipient == null || !recipient.active)) return;
            var message = new ChatMessage {
                Sender = sender,
                SenderName = DisplayName(self, sender),
                Recipient = submission.Recipient,
                RecipientName = recipient == null ? null : DisplayName(recipient, submission.Recipient),
                Text = text,
            };
            if (!online) {
                Deliver(self, message);
                return;
            }
            serverHistory.Enqueue(message);
            Trim(serverHistory);

            if (recipient != null) {
                Deliver(self, message);
                if (!ReferenceEquals(self, recipient))
                    Deliver(recipient, message);
                return;
            }
            Deliver(PlayerHandler.data, message);
            foreach (var entry in PlayerHandler.Players)
                if (!ReferenceEquals(entry.Value, PlayerHandler.data))
                    Deliver(entry.Value, message);
        }

        private static void Deliver(BehaviorEntity.Animal player, ChatMessage message) {
            if (player == null || !player.active || !player.Is(out PlayerChatBehavior chat) || chat.egress == null) return;
            var recipients = player.IsOwner ? Array.Empty<NetPeer>() : chat.remoteRecipient;
            if (recipients != null) chat.egress.Fire(message, recipients: recipients);
        }

        private void Replay(NetPeer peer) {
            if (PlayerHandler.GetPlayerId(peer) != self.info.rtEntityId) return;
            int joinIndex = PlayerConnection.GetJoinIndex(peer);
            if (joinIndex == 0) return;
            remoteRecipient ??= new[] { peer };
            if (initializedConnections.Add(joinIndex) && Settings.ReplayForNewConnections) {
                Trim(serverHistory);
                foreach (ChatMessage message in serverHistory)
                    if (message.Recipient == 0 || message.Recipient == joinIndex || message.Sender == joinIndex)
                        egress.Fire(message, recipients: remoteRecipient);
            }
        }

        private static void Trim(Queue<ChatMessage> history) {
            int limit = Settings.RetentionLength;
            if (limit < 0) return;
            while (history.Count > limit) history.Dequeue();
        }

        private void Receive(ChatMessage message) {
            if (!self.IsOwner) return;
            localHistory.Enqueue(message);
            Trim(localHistory);
            lastMessageTime = Time.unscaledTime;
            if (panel != null && localHistory.Count != 0) AddRow(message);
        }

        public override void InitializeVisual(BehaviorEntity.Animal self) {
            if (!self.IsOwner || panel != null) return;
            RegisterStreams();
            panel = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Prefabs/GameUI/PlayerChat/PlayerChat"),
                GameUIManager.UIHandle.transform);
            messagePrefab = Resources.Load<GameObject>("Prefabs/GameUI/PlayerChat/Message");
            input = panel.GetComponentInChildren<TMP_InputField>(true);
            scroll = panel.GetComponentInChildren<ScrollRect>(true);
            input.richText = false;
            input.characterLimit = MaxMessageLength;
            input.onSubmit.AddListener(Submit);
            input.onEndEdit.AddListener(_ => CloseInput());
            input.gameObject.SetActive(false);
            Trim(localHistory);
            foreach (ChatMessage message in localHistory) AddRow(message);
            InputPoller.AddBinding(new ActionBind(ChatBinding, ToggleInput, ActionBind.Exclusion.ExcludeAll,
                ActionBind.Policy.Down), ChatToggle, ChatLayer);
            RefreshView();
        }

        private void AddRow(ChatMessage message) {
            var row = UnityEngine.Object.Instantiate(messagePrefab, scroll.content);
            var name = row.transform.Find("Name").GetComponent<TMP_Text>();
            var body = row.GetComponent<TMP_Text>();
            name.richText = body.richText = false;
            string author = $"{message.SenderName} [{message.Sender}]";
            name.text = message.Recipient == 0 ? author : $"Whisper · {author} → {message.RecipientName} [{message.Recipient}]";
            body.text = message.Text;
            rows.Enqueue(row);
            scrollToBottom = true;
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        }

        private void ToggleInput(float axis) {
            if (inputChangedFrame == Time.frameCount || !CanChat) return;
            if (typing) {
                CloseInput();
                return;
            }
            typing = true;
            inputChangedFrame = Time.frameCount;
            InputPoller.AddContextFence(ChatInput, TypingLayer, ActionBind.Exclusion.ExcludeAll);
            InputPoller.AddBinding(new ActionBind(ChatBinding, ToggleInput, ActionBind.Exclusion.ExcludeAll,
                ActionBind.Policy.Down), ChatToggle, TypingLayer);
            RefreshView();
            if (input.placeholder is TMP_Text prompt)
                prompt.text = TransportManager.Instance.IsRunning ? "Message or /w <player number> <message>" : "Message";
            input.gameObject.SetActive(true);
            input.Select();
            input.ActivateInputField();
        }

        private void Submit(string value) {
            if (!typing || inputChangedFrame == Time.frameCount) return;
            string text = value.Trim();
            int recipient = 0;
            string[] parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 0 && parts[0].Equals("/w", StringComparison.OrdinalIgnoreCase)) {
                if (parts.Length != 3 || !int.TryParse(parts[1], out recipient) || recipient <= 0) {
                    CloseInput();
                    return;
                }
                text = parts[2].Trim();
            }
            if (text.Length != 0 && CanChat && (recipient == 0 || TransportManager.Instance.IsRunning)) {
                ingress.Fire(new Submission { Text = text, Recipient = recipient });
                input.SetTextWithoutNotify(string.Empty);
            }
            CloseInput();
        }

        private void CloseInput() {
            if (!typing) return;
            typing = false;
            inputChangedFrame = Time.frameCount;
            InputPoller.RemoveBinding(ChatToggle, TypingLayer);
            InputPoller.RemoveContextFence(ChatInput, TypingLayer);
            input.DeactivateInputField();
            // End edit can run while EventSystem is already handing focus to another control.
            var eventSystem = EventSystem.current;
            if (eventSystem != null && !eventSystem.alreadySelecting && eventSystem.currentSelectedGameObject == input.gameObject)
                eventSystem.SetSelectedGameObject(null);
            input.gameObject.SetActive(false);
        }

        private void SetCursorOverride(bool enabled) {
            if (hasCursorOverride == enabled) return;
            hasCursorOverride = enabled;
            if (enabled) InputPoller.AddStackPoll(new ActionBind(ChatInput, _ => InputPoller.SetCursorLock(false)), "CursorLock");
            else InputPoller.RemoveStackPoll(ChatInput, "CursorLock");
        }

        public override void Update(BehaviorEntity.Animal self) {
            if (self.context == BehaviorEntity.UpdateContext.Sync && self.IsOwner) Trim(serverHistory);
            if (self.context != BehaviorEntity.UpdateContext.Visual || panel == null) return;
            if (typing && !CanChat) CloseInput();
            RefreshView();
        }

        private void RefreshView() {
            Trim(localHistory);
            while (rows.Count > localHistory.Count) {
                var row = rows.Dequeue();
                row.SetActive(false);
                UnityEngine.Object.Destroy(row);
            }
            var settings = Settings;
            // The EventSystem assigns the new selection after the textbox's end-edit callback.
            var selected = EventSystem.current?.currentSelectedGameObject;
            bool scrollHasFocus = selected != null && selected.activeInHierarchy && selected.transform.IsChildOf(scroll.transform);
            bool showMessages = !settings.HideChat && rows.Count > 0
                && (typing || scrollHasFocus || Time.unscaledTime - lastMessageTime < settings.ChatRefreshLength);
            SetCursorOverride(typing || (showMessages && scrollHasFocus));
            scroll.gameObject.SetActive(showMessages);
            panel.SetActive(typing || showMessages);
            if (showMessages && scrollToBottom) {
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = 0;
                scrollToBottom = false;
            }
        }

        public override void DisposeVisual(BehaviorEntity.Animal self) {
            if (panel == null) return;
            CloseInput();
            SetCursorOverride(false);
            InputPoller.RemoveBinding(ChatToggle, ChatLayer);
            UnityEngine.Object.Destroy(panel);
            panel = null;
            rows.Clear();
        }

        public override void Disable(BehaviorEntity.Animal self) {
            DisposeVisual(self);
            ingress?.Dispose();
            egress?.Dispose();
            ingress = null;
            egress = null;
            remoteRecipient = null;
        }

        private struct Submission {
            public string Text;
            public int Recipient;
        }

        private struct ChatMessage {
            public int Sender, Recipient;
            public string SenderName, RecipientName, Text;
        }

        private sealed class DeliveryStream : NetEventStream<ChatMessage>, ITransportEventListener {
            private readonly Action<NetPeer> subscribed;

            public DeliveryStream(Action<ChatMessage> receive, Action<NetPeer> subscribed)
                : base("PlayerChat.Delivery", NetworkPermission.Server, NetworkPermission.Owner, receive) {
                this.subscribed = subscribed;
            }

            void ITransportEventListener.OnSubscribed(NetPeer peer) => subscribed(peer);
        }
    }
}
