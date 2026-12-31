using UnityEngine;
using Arterra.Core.Network;
using Arterra.Core.Network.Authentication;
using System;
using Arterra.Core.Events;
using Arterra.Engine.Terrain;
using Arterra.GamePlay.Interaction;
using Arterra.Configuration;
using Arterra.GamePlay.UI;
using Unity.Mathematics;
using Arterra.Core.Storage;
using Arterra.Data.Entity.Behavior;
using Arterra.Utils;
using Arterra.Data.Entity;
using Arterra.Core;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using LiteNetLib;



namespace Arterra.Configuration.Gameplay{
    /// <summary>
    /// Settings describing different game settings the player can play with.
    /// These settings may drastically change the game's difficulty and
    /// can drastically change the player's experience.
    /// </summary>
    [Serializable]
    public struct Gamemodes {
        /// <summary> Whether the player can toggle flight; whether the player can fly </summary>
        [UIModifiable(CallbackName = "Gamemode:Flight")]
        public bool Flight;
        /// <summary> Whether the player can recieve damage or die. Whether health is a concept for the player. </summary>
        [UIModifiable(CallbackName = "Gamemode:Invulnerability")]
        public bool Invulnerability;
        /// <summary> Whether the player will collide with solid objects and be subject to in-game forces.</summary>
        [UIModifiable(CallbackName = "Gamemode:Intangibility")]
        public bool Intangiblity;
        /// <summary> Whether the player can keep their inventory on death </summary>
        [UIModifiable(CallbackName = "Gamemode:KeepInventory")]
        public bool KeepInventory;
        /// <summary> Whether or not the player can access the spectator camera </summary>
        [UIModifiable(CallbackName = "Gamemode:Spectator")]
        public bool SpectatorView;

        /// <summary> Whether or not the player can access the infinite resource inventory </summary>
        [UIModifiable(CallbackName = "Gamemode:ResourceInventory")]
        public bool ResourceInventory;
        [UIModifiable(CallbackName = "EnableMultiplayer")]
        // <summary> Whether this world will become available for discovery via the configured network </summary>
        public bool EnableMultiplayer;
        /// <summary> Whether or not the player's cursor is shown. </summary>
        [UIModifiable(CallbackName = "ToggleUICrosshair")]
        public bool ShowCrosshair;
    }
}

namespace Arterra.GamePlay{
    /// <summary> The root handler of the currently active player.  </summary>
    /// <remarks> If the player runtime entity were analogous to the 
    /// player's current body, this class would be the player's soul </remarks>///  
    public static class PlayerHandler {
        public static readonly ConcurrentDictionary<NetPeer, BehaviorEntity.Animal> Players = new();
        public static event Action<Guid> PlayerDisconnected;
        private static readonly HashSet<Guid> playerIds = new();

        public static bool IsPlayer(Entity entity) {
            if (entity == null) return false;
            return playerIds.Contains(entity.info.rtEntityId);
        }

        // A default connection denotes this machine's local player.
        public static Guid GetPlayerId(NetPeer peer = default) {
            var player = peer != null ? (Players.TryGetValue(peer, out var remote) ? remote : null) : data;
            return player == null ? Guid.Empty : player.info.rtEntityId;
        }
        private static AccountId localAccount;
        /// <summary>The current active runtime player entity.</summary>
        public static BehaviorEntity.Animal data;
        /// <summary>The inventory behavior of the locally controlled player.</summary>
        public static PlayerInventoriesBehavior Inventory =>
            data != null && data.Is(out PlayerInventoriesBehavior inventory) ? inventory : null;

        /// <summary>The transform of the Unity gameobject representing the viewer.</summary>
        public static Transform Viewer;
        /// <summary> The transform of the current Unity MainCamera  </summary>
        public static Transform Camera;
        /// <summary> Whether or not the player is active; whether or not
        /// the user has control of the player instance  </summary>
        public static bool active => localTerrainReady && !LocalSpawnPending;
        internal static bool LocalSpawnPending { get; private set; }
        private static readonly HashSet<BehaviorEntity.Animal> pendingPlacement = new();
        private static bool sessionReady;
        private static bool localTerrainReady;
        private static bool respawning;

        internal static void WaitForLocalTerrain() => localTerrainReady = false;

        /// <summary>
        /// Initializes the player and retrieves or creates a behavior-model runtime entity.
        /// </summary>
        public static void Initialize(Action onInitialized = null) {
            Viewer = GameObject.Find("Viewer").transform;
            Camera = Viewer.Find("CameraHandler");

            sessionReady = false;
            localTerrainReady = false;
            LocalSpawnPending = false;
            pendingPlacement.Clear();
            respawning = false;
            Players.Clear();
            playerIds.Clear();
            localAccount = ClientAuthentication.LocalAccount;
            if (NetworkManager.IsActingServer) PlayerStorage.Initialize();
            else PlayerStorage.Release();
            if (NetworkManager.IsActingServer) {
                if (!TryLoadExistingPlayer(FinishInitialize))
                CreateLocalPlayer(FinishInitialize, initializing: true);
            } else {
                data = PlayerConnection.TakeInitialPlayer();
                playerIds.Add(data.info.rtEntityId);
                EntityManager.DeserializeEntity(data, () => {
                    FinishInitialize();
                });
            }

            void FinishInitialize() {
                SpectatorController.Initialize();
                ArterraRuntime.MainLoopUpdateTasks.Enqueue(new ArterraRuntime.IndirectUpdate(Update));
                ArterraRuntime.MainFixedUpdateTasks.Enqueue(new ArterraRuntime.IndirectUpdate(FixedUpdate));
                LoadingHandler.OnStartupTasksFinished += OnStartupReady;
                onInitialized?.Invoke();
            }
        }

        private static void OnStartupReady() {
            if (data == null || !data.active) return;
            if (!NetworkManager.IsActingServer) PlayerConnection.AcknowledgeReady(data.info.rtEntityId);
            sessionReady = true;
            localTerrainReady = true;
        }

        private static void Update(MonoBehaviour mono) {
            if (!sessionReady) return;

            if (active) data?.UpdateSynchronous();
            foreach (var pair in Players) {
                if (ReferenceEquals(pair.Value, data) || pendingPlacement.Contains(pair.Value)) continue;
                pair.Value.UpdateSynchronous();
            }
        }

        private static void FixedUpdate(MonoBehaviour mono) {
            if (!sessionReady) return;

            if (active) data?.Update(BehaviorEntity.UpdateContext.Simulation);
            foreach (var pair in Players) {
                if (ReferenceEquals(pair.Value, data) || pendingPlacement.Contains(pair.Value)) continue;
                pair.Value.Update(BehaviorEntity.UpdateContext.Simulation);
            }
        }

        /// <summary>Releases the player handler and all resources tied to handling the player. </summary>
        public static void Release(){
            sessionReady = false;
            localTerrainReady = false;
            LocalSpawnPending = false;
            LoadingHandler.OnStartupTasksFinished -= OnStartupReady;
            InputPoller.SetCursorLock(false); //Release Cursor Lock
            data?.DisposeVisual();
            SaveAll();
            pendingPlacement.Clear();
            Players.Clear();
            playerIds.Clear();
            PlayerStorage.Release();
            PanelNavbarManager.Release();
        }
        

        /// <summary>Save registered players and the local player. Invoke on the main thread.</summary>
        public static void SaveAll() {
            if (!PlayerStorage.IsInitialized) return;
            if (!pendingPlacement.Contains(data)) PlayerStorage.Capture(localAccount, data);
            foreach (var pair in Players) {
                if (!pendingPlacement.Contains(pair.Value) && PlayerConnection.TryGetAccount(pair.Key, out var account))
                    PlayerStorage.Capture(account, pair.Value);
            }
            PlayerStorage.Save();
        }

        /// <summary>Load and register saved data for an authenticated peer; does not initialize or spawn the entity.
        /// Returns null for a new account. The caller creates its player and calls RegisterPlayer.</summary>
        public static BehaviorEntity.Animal LoadPlayer(NetPeer peer) {
            var account = RequireAccount(peer);
            if (Players.TryGetValue(peer, out var current)) return current;
            var player = PlayerStorage.Load(account);
            if (player != null) RegisterPlayer(peer, player);
            return player;
        }

        /// <summary>Invoked at the entity boundary after authentication; mapping precedes behavior setup.</summary>
        internal static async Task<BehaviorEntity.Animal> SpawnPlayerAsync(NetPeer peer) {
            var player = LoadPlayer(peer);
            if (player != null) {
                await EntityManager.DeserializeEntityAsync(player);
                return player;
            }
            var token = StartupPlacer.Token;
            var account = RequireAccount(peer);
            int3 anchor = await StartupPlacer.GetAnchorAsync();
            token.ThrowIfCancellationRequested();
            if (!RequireAccount(peer).Equals(account)) throw new OperationCanceledException();
            uint index = (uint)Config.CURRENT.Generation.Entities.RetrieveIndex("Player");
            player = (BehaviorEntity.Animal)Config.CURRENT.Generation.Entities.Reg[(int)index].Entity;
            RegisterPlayer(peer, player);
            await PlacePeerAsync(peer, player, index, anchor, previous: null, token);
            return player;
        }

        /// <summary>Associate an existing player with an authenticated connection, including after respawn.</summary>
        public static void RegisterPlayer(NetPeer peer, BehaviorEntity.Animal player) {
            RequireAccount(peer);
            if (player == null) throw new System.ArgumentNullException(nameof(player));
            if (Players.TryGetValue(peer, out var previous))
                playerIds.Remove(previous.info.rtEntityId);
            Players[peer] = player;
            if (player.info.rtEntityId != Guid.Empty)
                playerIds.Add(player.info.rtEntityId);
        }

        public static void SavePlayer(NetPeer peer) {
            var account = RequireAccount(peer);
            if (!Players.TryGetValue(peer, out var player) || pendingPlacement.Contains(player)) return;
            PlayerStorage.Capture(account, player);
            PlayerStorage.Save();
        }

        private static AccountId RequireAccount(NetPeer peer) {
            if (!PlayerStorage.IsInitialized) throw new InvalidOperationException("Open a local world before accessing its player saves.");
            if (!PlayerConnection.TryGetAccount(peer, out var account))
                throw new UnauthorizedAccessException("Authenticate the connection before accessing player data.");
            return account;
        }

        // Pending authentication work checks the connection before creating another player.
        internal static void RemovePeer(NetPeer peer, AccountId account) {
            if (!Players.TryGetValue(peer, out var player)) return;
            try {
                if (PlayerStorage.IsInitialized && !pendingPlacement.Contains(player)
                    && EntityManager.ESTree.Contains(player.info.rtEntityId)) {
                    PlayerStorage.Capture(account, player);
                    PlayerStorage.Save();
                }
            } finally {
                EntityManager.ReleaseEntity(player.info.rtEntityId);
                Players.TryRemove(peer, out _);
                playerIds.Remove(player.info.rtEntityId);
                PlayerDisconnected?.Invoke(player.info.rtEntityId);
            }
        }

        public static bool TryLoadExistingPlayer(Action cb = null) {
            if (data != null) playerIds.Remove(data.info.rtEntityId);
            data = PlayerStorage.IsInitialized ? PlayerStorage.Load(localAccount) : null;
            if (data == null) return false;
            if (data.Is(out VitalityBehavior vitality) && vitality.IsDead) return false;
            playerIds.Add(data.info.rtEntityId);
            EntityManager.DeserializeEntity(data, () => {
                cb?.Invoke();
            });
            return true;
        }

        /// <summary> Respawns the player initiating the respawn process.
        /// This process will create a new runtime player instance
        /// at a set respawn location, abandoning the current active instance. </summary>
        /// <param name="cb">The option action to perform once respawned</param>
        public static void CreatePlayer(Action cb = null){
            if (!NetworkManager.IsActingServer) {
                RespawnRemote(cb);
                return;
            }
            CreateLocalPlayer(cb, initializing: false);
        }

        private static async void CreateLocalPlayer(Action completed, bool initializing) {
            if (respawning) return;
            respawning = true;
            LocalSpawnPending = true;
            var token = StartupPlacer.Token;
            var previous = data;
            BehaviorEntity.Animal replacement = null;
            try {
                int3 anchor = await StartupPlacer.GetAnchorAsync();
                token.ThrowIfCancellationRequested();
                uint index = (uint)Config.CURRENT.Generation.Entities.RetrieveIndex("Player");
                replacement = (BehaviorEntity.Animal)Config.CURRENT.Generation.Entities.Reg[(int)index].Entity;
                if (initializing) {
                    SetLocalPlayer(replacement);
                    await CreatePendingPlayerAsync(replacement, index, anchor, token);

                    // A first player starts the streaming driver before its placement can finish.
                    completed?.Invoke();
                    await StartupPlacer.ResolveAsync(anchor, replacement, () => ReferenceEquals(data, replacement), token,
                        () => FinishLocalPlayer(null, previous));
                } else {
                    await PlaceRespawnAsync(previous, replacement, index, anchor, token,
                        () => ReferenceEquals(data, previous), () => SetLocalPlayer(replacement),
                        () => FinishLocalPlayer(completed));
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception) {
                Debug.LogException(exception);
                if (replacement != null && ReferenceEquals(data, replacement))
                    SetLocalPlayer(previous);
                ReleasePendingPlayer(replacement);
                if (initializing) PauseHandler.Exit();
                else GameOverHandler.RestoreAfterFailedRespawn();
            } finally {
                if (!token.IsCancellationRequested) {
                    if (replacement != null) pendingPlacement.Remove(replacement);
                    LocalSpawnPending = false;
                    respawning = false;
                }
            }
        }

        internal static async Task<BehaviorEntity.Animal> RespawnPlayerAsync(NetPeer peer, Action<BehaviorEntity.Animal> capture) {
            var previous = Players[peer];
            var token = StartupPlacer.Token;
            int3 anchor = await StartupPlacer.GetAnchorAsync();
            token.ThrowIfCancellationRequested();
            if (!Players.TryGetValue(peer, out var current) || !ReferenceEquals(current, previous))
                throw new OperationCanceledException();
            uint index = (uint)Config.CURRENT.Generation.Entities.RetrieveIndex("Player");
            var replacement = (BehaviorEntity.Animal)Config.CURRENT.Generation.Entities.Reg[(int)index].Entity;
            await PlacePeerAsync(peer, replacement, index, anchor, previous, token, () => capture(replacement));
            return replacement;
        }

        private static async Task PlacePeerAsync(NetPeer peer, BehaviorEntity.Animal player, uint index, int3 anchor,
            BehaviorEntity.Animal previous, CancellationToken token, Action placed = null) {
            try {
                if (previous == null) {
                    await CreatePendingPlayerAsync(player, index, anchor, token);
                    await StartupPlacer.ResolveAsync(anchor, player, () => IsCurrent(player), token);
                } else {
                    await PlaceRespawnAsync(previous, player, index, anchor, token,
                        () => IsCurrent(previous), () => RegisterPlayer(peer, player), placed);
                }
            } catch {
                if (!token.IsCancellationRequested) {
                    if (IsCurrent(player)) {
                        if (previous == null) Players.TryRemove(peer, out _);
                        else RegisterPlayer(peer, previous);
                    }
                    ReleasePendingPlayer(player);
                }
                throw;
            } finally {
                if (!token.IsCancellationRequested) pendingPlacement.Remove(player);
            }

            bool IsCurrent(BehaviorEntity.Animal expected) =>
                Players.TryGetValue(peer, out var current) && ReferenceEquals(current, expected);
        }

        private static Task PlaceRespawnAsync(BehaviorEntity.Animal previous, BehaviorEntity.Animal replacement,
            uint index, int3 anchor, CancellationToken token, Func<bool> isCurrent, Action bind, Action placed) {
            // Chunk offload retains the current player. Keep that protection until the spawn terrain is ready.
            return StartupPlacer.ResolvePositionAsync(anchor, () => previous.active && isCurrent(), token, position => {
                bind();
                return CreatePendingPlayerAsync(replacement, index, position, token, () => {
                    previous.eventCtrl.RaiseEvent(GameEvent.Entity_Respawn, previous.info.rtEntityId,
                        replacement.info.rtEntityId, null, local: true);
                    placed?.Invoke();
                });
            });
        }

        private static async Task CreatePendingPlayerAsync(BehaviorEntity.Animal player, uint index, int3 position,
            CancellationToken token, Action initialized = null) {
            pendingPlacement.Add(player);
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = token.Register(() => completion.TrySetCanceled());
            EntityManager.CreateEntity(position, index, player, () => {
                playerIds.Add(player.info.rtEntityId);
                initialized?.Invoke();
                completion.TrySetResult(true);
            }, error => completion.TrySetException(error), token);
            await completion.Task;
        }

        private static void ReleasePendingPlayer(BehaviorEntity.Animal player) {
            if (player == null || player.info.rtEntityId == Guid.Empty) return;
            var id = player.info.rtEntityId;
            EntityManager.ReleaseEntity(id);
            EntityManager.AddHandlerEvent(() => playerIds.Remove(id));
        }

        private static async void RespawnRemote(Action completed) {
            if (respawning || data == null) return;
            respawning = true;
            var previous = data;
            var transport = TransportManager.Instance;
            uint session = transport.SessionVersion;
            try {
                var replacement = await PlayerConnection.RespawnAsync(previous.info.rtEntityId);
                var install = new CancellationTokenSource();
                Exception preparationError = null;

                // Chunk streaming can install a replica before the host finishes transferring the old player's state.
                // Queue the release directly before deserialization so the respawn snapshot takes precedence.
                EntityManager.AddHandlerEvent(() => {
                    if (!ReferenceEquals(data, previous) || !IsCurrentSession()) {
                        install.Cancel();
                        return;
                    }
                    try {
                        EntityManager.ReleaseE(replacement.info.rtEntityId);
                        SetLocalPlayer(replacement);
                    } catch (Exception exception) {
                        preparationError = exception;
                        install.Cancel();
                    }
                });
                EntityManager.DeserializeEntity(replacement, () => {
                    FinishLocalPlayer(completed);
                    install.Dispose();
                }, error => {
                    bool canceled = install.IsCancellationRequested;
                    install.Dispose();
                    if (preparationError != null || !canceled) FailRespawn(preparationError ?? error);
                    else if (IsCurrentSession()) {
                        respawning = false;
                        LoadingHandler.Dismiss();
                    }
                }, install.Token);
            } catch (Exception exception) {
                FailRespawn(exception);
            }

            bool IsCurrentSession() => transport.IsRunning && transport.SessionVersion == session;

            void FailRespawn(Exception exception) {
                Debug.LogException(exception);
                if (!IsCurrentSession()) return;
                respawning = false;
                GameOverHandler.RestoreAfterFailedRespawn();
            }
        }

        private static BehaviorEntity.Animal SetLocalPlayer(BehaviorEntity.Animal replacement) {
            var previous = data;
            SetPlayerBindings(previous, false);
            if (previous != null) playerIds.Remove(previous.info.rtEntityId);

            // Ownership must be visible before behavior initialization or rebinding.
            data = replacement;
            if (replacement != null && replacement.info.rtEntityId != Guid.Empty)
                playerIds.Add(replacement.info.rtEntityId);
            SetPlayerBindings(previous, true);
            return previous;
        }

        private static void FinishLocalPlayer(Action completed, BehaviorEntity.Animal previous = null) {
            // Newly created players receive their GUID during initialization.
            playerIds.Add(data.info.rtEntityId);
            previous?.eventCtrl.RaiseEvent(GameEvent.Entity_Respawn, previous.info.rtEntityId,
                data.info.rtEntityId, null, local: true);
            respawning = false;
            completed?.Invoke();
        }

        private static void SetPlayerBindings(BehaviorEntity.Animal player, bool bind) {
            if (bind) BindViewer(player);
            player?.eventCtrl.RaiseEvent(GameEvent.Entity_RebindPlayer,
                player.info.rtEntityId, null, bind, local: true);
        }

        // Attach before visual behaviors calculate offsets in the player's hierarchy.
        internal static void BindViewer(Entity player) {
            if (player == null || !ReferenceEquals(player, data) || data.controller == null) return;
            Viewer.SetParent(data.controller.transform, worldPositionStays: false);
            OctreeTerrain.viewer = data.controller.transform;
        }
    }
}
