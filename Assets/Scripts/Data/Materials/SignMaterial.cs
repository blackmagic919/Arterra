using Arterra.Configuration;
using Arterra.Core.Network;
using Arterra.Core.Storage;
using Arterra.Core;
using Arterra.Data.Item;
using Arterra.Data.Models;
using Arterra.Editor;
using Arterra.Engine.Audio;
using Arterra.GamePlay.Interaction;
using Arterra.GamePlay.UI;
using Arterra.GamePlay;
using LiteNetLib;
using System.Collections.Generic;
using System.Linq;
using System;
using TMPro;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Material {
    [Serializable]
    public struct SignText {
        public string Text;
    }

    [CreateAssetMenu(menuName = "Generation/MaterialData/Behaviors/Sign")]
    public sealed class SignMaterial : AttachablePlacedStructMat {
        public Color TextColor = new(.14f, .07f, .03f);
        public Sprite EditorIcon;
        public GameObject EditorPanel;
        [RegistryReference("AudioEvents")]
        public string OpenSound;
        [RegistryReference("AudioEvents")]
        public string CloseSound;
        [Tooltip("Text placement in model order, with offsets relative to the center of the voxel.")]
        public TextSurface[] TextSurfaces;

        [Serializable]
        public struct TextSurface {
            public float3 Offset;
            public bool Reverse;
            public Vector2 Size;
        }

        public override void Preset(MaterialData self) {
            base.Preset(self);
            SignEditing.Initialize();
        }

        public override MaterialEditAction OnRemoving(int3 coord, Entity.Entity caller, in MapData current, ref MapData desired) {
            if (!current.IsSolid || (desired.material == current.material && desired.SolidDensity >= current.SolidDensity))
                return MaterialEditAction.Allow;
            return SignEditing.TryOpen(caller, coord, this) ? MaterialEditAction.Consume : MaterialEditAction.Allow;
        }

        public override IItem OnRemoved(int3 coord, in MapData current, in MapData desired) {
            if (current.material != desired.material || !desired.IsSolid) {
                SignEditing.OnRemoved(coord);
                CPUMapManager.ClearMapMetaData(coord);
            }
            return null;
        }

        public override void PrimeGeneratedMeta(in MaterialMetaContext context, ref MapMetadata metadata) {
            if (metadata.TryGet(out MaterialData.MetaConstructor constructor)) {
                metadata = metadata.Remove<MaterialData.MetaConstructor>();
                if (constructor.ConfigSettings.value is { Count: > 0 } settings)
                    metadata = metadata.Set(new SignText { Text = settings[0] });
            }

            if (!context.VoxelData.IsSolid || TextSurfaces == null ||
                !metadata.TryGet(out SignText saved) || string.IsNullOrWhiteSpace(saved.Text)) return;

            if (!metadata.TryGet(out ModelRenderInfo model)) {
                var generation = Config.CURRENT.Generation;
                var material = generation.Materials.value.MaterialDictionary.Retrieve(context.VoxelData.material);
                string modelName = material.RetrieveKey((int)material.terrainData.ModelIndex);
                if (!generation.Models.Contains(modelName)) return;
                model = generation.Models.Retrieve(modelName).DefaultRenderInfo;
            }
            if ((byte)model.Direction >= ModelRenderInfo.OrientationCount || model.Variant >= TextSurfaces.Length) return;

            TextSurface surface = TextSurfaces[model.Variant];
            int3x3 rotation = ModelRenderInfo.GetRotation(model.Direction);
            var terrain = Config.CURRENT.Quality.Terrain.value;
            float fullness = (context.VoxelData.SolidDensity / 255f - terrain.IsoLevel) / (1f - terrain.IsoLevel);
            if (!(fullness > 0f)) return;

            var display = new GameObject("Sign Text", typeof(TextMeshPro));
            metadata = metadata.TrackResource(new SignTextView(display));
            var position = CPUMapManager.GSToWS(context.GCoord + math.mul((float3x3)rotation, surface.Offset) * fullness);
            float3 facing = (float3)rotation.c2 * (surface.Reverse ? 1f : -1f);
            display.transform.SetPositionAndRotation(position, Quaternion.LookRotation(facing, (float3)rotation.c1));
            display.transform.localScale = Vector3.one * (fullness * terrain.lerpScale);

            var text = display.GetComponent<TextMeshPro>();
            text.text = saved.Text;
            text.richText = false;
            text.color = TextColor;
            text.alignment = TextAlignmentOptions.Center;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.enableAutoSizing = true;
            text.fontSizeMin = 1;
            text.fontSizeMax = 4;
            text.rectTransform.sizeDelta = surface.Size;
        }

        private sealed class SignTextView : IDisposable {
            private readonly GameObject display;
            public SignTextView(GameObject display) => this.display = display;

            public void Dispose() {
                if (Application.isPlaying) Destroy(display);
                else DestroyImmediate(display);
            }
        }
    }

    internal sealed class SignEditing : IDisposable {
        private const string Panel = "Sign:Editor";
        private const string CloseBind = "Sign:Close";
        private const string Layer = "3.4::SignEditor";
        private static readonly Guid Reference = NetworkReferenceId.FromName("SignEditor");
        private static SignEditing instance;

        private readonly NetEventStream<OpenRequest> open;
        private readonly EditStream edits;
        private readonly Dictionary<Guid, (Guid Token, int3 Coord, ChunkGenerationDriver.GenerationState Chunk)> sessions = new();
        private ArterraRuntime.IndirectUpdate watch;
        private SignEditorView view;
        private (string Name, int3 Position) closeSound;

        internal static void Initialize() {
            if (ArterraRuntime.instance == null) return;
            instance?.Dispose();
            instance = new SignEditing();
        }

        private SignEditing() {
            open = new NetEventStream<OpenRequest>("Open", recieveEvent: Show);
            open.Register(Reference);
            edits = new EditStream(this);
            edits.Register(Reference);
            TransportManager.Instance.Stopped += Reset;
            PlayerHandler.PlayerDisconnected += Forget;
        }

        internal static bool TryOpen(Entity.Entity player, int3 coord, SignMaterial sign) {
            if (instance == null || player == null || !player.active || !player.IsAuthority || !PlayerHandler.IsPlayer(player) ||
                !sign.EditorPanel || !sign.EditorIcon ||
                !CPUMapManager.TryGetChunkInfo(CPUMapManager.GSToCS(coord), out var chunk)) return false;

            var recipients = player.IsOwner ? Array.Empty<NetPeer>() : PlayerHandler.Players
                .Where(entry => ReferenceEquals(entry.Value, player)).Select(entry => entry.Key).ToArray();
            if (!player.IsOwner && recipients.Length == 0) return false;

            var id = player.info.rtEntityId;
            var token = Guid.NewGuid();
            instance.sessions[id] = (token, coord, chunk.Generation);
            CPUMapManager.TryGetExistingMapMeta(coord, out SignText saved);
            instance.open.Fire(new OpenRequest { Player = id, Token = token, Coord = coord, Text = saved.Text }, recipients: recipients);
            return true;
        }

        private void Show(OpenRequest request) {
            var player = PlayerHandler.data;
            if (player == null || request.Player != player.info.rtEntityId || !TryGetSign(request.Coord, out var sign) ||
                !sign.EditorPanel || !sign.EditorIcon) return;

            ClosePanel();
            void Close() {
                edits.Fire(new EditRequest { Token = request.Token, Close = true });
                ClosePanel();
            }
            view = new SignEditorView(sign.EditorPanel, sign.EditorIcon, request.Text,
                text => edits.Fire(new EditRequest { Token = request.Token, Text = text }), Close);
            closeSound = (sign.CloseSound, request.Coord);
            PanelNavbarManager.Add(view, Panel);
            PanelNavbarManager.Activate(Panel);
            AudioManager.CreateEvent(sign.OpenSound, (float3)request.Coord);
            InputPoller.AddStackPoll(new ActionBind(Panel, _ => InputPoller.SetCursorLock(false)), "CursorLock");
            InputPoller.AddContextFence(Panel, Layer, ActionBind.Exclusion.ExcludeAll);
            InputPoller.AddBinding(new ActionBind("Open Inventory", _ => Close(), ActionBind.Exclusion.ExcludeLayer,
                ActionBind.Policy.Down), CloseBind, Layer);

            watch = new ArterraRuntime.IndirectUpdate(mono => {
                if (!player.active || !ReferenceEquals(player, PlayerHandler.data) || !TryGetSign(request.Coord, out _)) ClosePanel();
            });
            ArterraRuntime.MainLoopUpdateTasks.Enqueue(watch);
        }

        private void Apply(Guid player, EditRequest request) {
            if (!sessions.TryGetValue(player, out var session) || session.Token != request.Token) return;
            if (request.Close) { sessions.Remove(player); return; }
            if (request.Text == null || request.Text.Length > SignEditorView.TextLimit ||
                !CPUMapManager.TryGetChunkInfo(CPUMapManager.GSToCS(session.Coord), out var chunk) ||
                !ReferenceEquals(session.Chunk, chunk.Generation) || !TryGetSign(session.Coord, out _)) return;

            CPUMapManager.SetExistingMapMeta(session.Coord, new SignText { Text = request.Text });
        }

        private static bool TryGetSign(int3 coord, out SignMaterial sign) {
            sign = null;
            MapData voxel = CPUMapManager.SampleMap(coord);
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            return !voxel.IsNull && voxel.IsSolid && materials.Contains(voxel.material) && materials.Retrieve(voxel.material).Is(out sign);
        }

        internal static void OnRemoved(int3 coord) {
            if (instance == null) return;
            foreach (var session in instance.sessions.Where(entry => entry.Value.Coord.Equals(coord)).ToArray())
                instance.sessions.Remove(session.Key);
        }

        private void Forget(Guid player) => sessions.Remove(player);

        private void ClosePanel() {
            if (view == null) return;
            bool wasVisible = view.Root.activeInHierarchy;
            if (watch != null) watch.Active = false;
            watch = null;
            view = null;
            InputPoller.RemoveStackPoll(Panel, "CursorLock");
            InputPoller.RemoveBinding(CloseBind, Layer);
            InputPoller.RemoveContextFence(Panel, Layer);
            PanelNavbarManager.Remove(Panel);
            if (wasVisible) PanelNavbarManager.Deactivate();
            AudioManager.CreateEvent(closeSound.Name, (float3)closeSound.Position);
        }

        private void Reset(Exception _) {
            sessions.Clear();
            ClosePanel();
        }

        public void Dispose() {
            Reset(null);
            TransportManager.Instance.Stopped -= Reset;
            PlayerHandler.PlayerDisconnected -= Forget;
            edits.Dispose();
            open.Dispose();
        }

        private struct OpenRequest {
            public Guid Player, Token;
            public int3 Coord;
            public string Text;
        }

        private struct EditRequest {
            public Guid Token;
            public string Text;
            public bool Close;
        }

        private sealed class EditStream : NetEventStream<EditRequest> {
            private readonly SignEditing editor;
            internal EditStream(SignEditing editor) : base("Edit", NetworkPermission.All, NetworkPermission.Server,
                request => editor.Apply(PlayerHandler.GetPlayerId(), request)) => this.editor = editor;

            protected override void ReceiveRemoteWrite(EditRequest request, NetPeer peer) =>
                editor.Apply(PlayerHandler.GetPlayerId(peer), request);
        }
    }
}
