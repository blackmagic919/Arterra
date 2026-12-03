using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arterra.GamePlay;
using LiteNetLib;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Data.Entity.Behavior;
using Newtonsoft.Json;
using Arterra.Core.Storage;

namespace Arterra.Core.Network.Authentication {
    /// <summary>Creates the owning player after discovery has authenticated its connection. Main-thread only.</summary>
    public sealed class PlayerConnection : ITransportEventListener {
        private static readonly Guid Reference = new("2ff008b2-eccf-46b8-b02b-7d43f266177b");
        private const ushort Begin = 1, Accepted = 4, Rejected = 5, Ready = 6, Respawn = 7;
        internal const int HostJoinIndex = 1;

        private static readonly PlayerConnection instance = new();
        private readonly Dictionary<NetPeer, (AccountId Account, int JoinIndex)> admissions = new();
        private readonly Dictionary<NetPeer, NetworkSource> sources = new();

        private readonly HashSet<NetPeer> respawning = new();
        private int lastJoinIndex = HostJoinIndex;
        private static string initialPlayerJson;

        public static bool TryGetAccount(NetPeer peer, out AccountId account) {
            bool admitted = instance.admissions.TryGetValue(peer, out var admission);
            account = admission.Account;
            return admitted;
        }

        internal static int GetJoinIndex(NetPeer peer) =>
            instance.admissions.TryGetValue(peer, out var admission) ? admission.JoinIndex : 0;

        internal static void PublishHostJoinIndex() {
            if (PlayerHandler.data is { active: true } player && player.Is(out PlayerIdentityBehavior identity))
                identity.SetJoinIndex(HostJoinIndex);
        }

        public static void Initialize() {
            var transport = TransportManager.Instance;
            transport.PeerDisconnected -= instance.Disconnected;
            transport.Stopped -= instance.Stopped;
            instance.admissions.Clear();
            instance.sources.Clear();
            instance.respawning.Clear();
            instance.lastJoinIndex = HostJoinIndex;
            initialPlayerJson = null;

            transport.Register(Reference, instance);
            transport.PeerDisconnected += instance.Disconnected;
            transport.Stopped += instance.Stopped;
        }

        public static async Task JoinAsync(CancellationToken token) {
            var transport = TransportManager.Instance;
            var response = await transport.RequestEventAsync(transport.Server, Reference, Begin, Array.Empty<byte>(), token);
            if (response.EventId != Accepted) throw new InvalidOperationException("Host rejected player setup.");
            initialPlayerJson = Encoding.UTF8.GetString(response.Payload);
        }

        internal static async Task<BehaviorEntity.Animal> RespawnAsync(Guid playerId) {
            var transport = TransportManager.Instance;
            var response = await transport.RequestEventAsync(transport.Server, Reference, Respawn, playerId.ToByteArray());
            if (response.EventId != Accepted) throw new InvalidOperationException("Host rejected respawn.");
            return JsonConvert.DeserializeObject<Registerable<BehaviorEntity.Animal>>(Encoding.UTF8.GetString(response.Payload)).Value;
        }

        internal static BehaviorEntity.Animal TakeInitialPlayer() {
            if (string.IsNullOrEmpty(initialPlayerJson))
                throw new InvalidOperationException("Authenticate and receive the owning player before opening the client world.");

            var player = JsonConvert.DeserializeObject<Registerable<BehaviorEntity.Animal>>(initialPlayerJson).Value;
            initialPlayerJson = null;
            return player;
        }

        internal static void AcknowledgeReady(Guid playerId) => TransportManager.Instance.SendEvent(
            TransportManager.Instance.Server, Reference, Ready, playerId.ToByteArray());

        public void OnEvent(TransportEvent message) {
            if (!TransportManager.Instance.IsServer) return;

            if (message.EventId == Begin) SpawnAsync(message);
            else if (message.EventId == Respawn) RespawnAsync(message);
            else if (message.EventId == Ready) {
                if (message.Payload.Length != 16 || !admissions.ContainsKey(message.Peer)
                    || PlayerHandler.GetPlayerId(message.Peer) != new Guid(message.Payload)) Reject(message);
            }
            else Reject(message);
        }

        private async void SpawnAsync(TransportEvent message) {
            var transport = TransportManager.Instance;
            uint session = transport.SessionVersion;
            if (!transport.TryGetUser(message.Peer, out var userId) || admissions.ContainsKey(message.Peer)) {
                Reject(message);
                return;
            }

            var account = new AccountId("Arterra", NetworkManager.Service.BaseUrl + "/" + userId.ToString("D"));
            if (admissions.Values.Any(admission => admission.Account.Equals(account)) || userId == NetworkManager.Service.UserId) {
                Reject(message);
                return;
            }
            admissions.Add(message.Peer, (account, ++lastJoinIndex));

            try {
                var spawned = new TaskCompletionSource<BehaviorEntity.Animal>(TaskCreationOptions.RunContinuationsAsynchronously);
                EntityManager.AddHandlerEvent(async () => {
                    try {
                        if (!Current()) throw new OperationCanceledException("Peer left during player setup.");
                        spawned.SetResult(await PlayerHandler.SpawnPlayerAsync(message.Peer));
                    } catch (Exception exception) {
                        spawned.SetException(exception);
                    }
                });

                var runtimePlayer = await spawned.Task;
                if (!Current()) throw new OperationCanceledException("Peer left during player setup.");

                sources.Add(message.Peer, new NetworkSource(message.Peer, runtimePlayer.info.rtEntityId));

                byte[] payload = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new Registerable<BehaviorEntity.Animal>(runtimePlayer)));
                TransportManager.Instance.SendEvent(message.Peer, Reference, Accepted, payload, message.MessageId);

            } catch (Exception exception) {
                Debug.LogException(exception);
                if (Current()) {
                    Reject(message);
                    transport.Disconnect(message.Peer);
                }
            }

            bool Current() => transport.IsRunning && transport.SessionVersion == session
                && admissions.ContainsKey(message.Peer);
        }

        private async void RespawnAsync(TransportEvent message) {
            var transport = TransportManager.Instance;
            uint session = transport.SessionVersion;
            if (!admissions.ContainsKey(message.Peer) || message.Payload.Length != 16
                || PlayerHandler.GetPlayerId(message.Peer) != new Guid(message.Payload)
                || !PlayerHandler.Players.TryGetValue(message.Peer, out var previous)
                || !previous.Is(out VitalityBehavior vitality) || !vitality.IsDead
                || !respawning.Add(message.Peer)) {
                Reject(message);
                return;
            }

            try {
                byte[] payload = null;
                var completion = new TaskCompletionSource<BehaviorEntity.Animal>(TaskCreationOptions.RunContinuationsAsynchronously);
                EntityManager.AddHandlerEvent(async () => {
                    try {
                        if (!Current()) throw new OperationCanceledException();
                        completion.TrySetResult(await PlayerHandler.RespawnPlayerAsync(message.Peer, player =>
                            payload = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new Registerable<BehaviorEntity.Animal>(player)))));
                    } catch (Exception exception) { completion.TrySetException(exception); }
                });
                await completion.Task;
                if (!Current()) return;
                transport.SendEvent(message.Peer, Reference, Accepted, payload, message.MessageId);
            } catch (Exception exception) {
                if (Current()) {
                    Debug.LogException(exception);
                    Reject(message);
                }
            } finally { respawning.Remove(message.Peer); }

            bool Current() => transport.IsRunning && transport.SessionVersion == session
                && admissions.ContainsKey(message.Peer);
        }

        private static void Reject(TransportEvent message) {
            Debug.LogWarning($"[{System.DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} UTC] [Network Auth] Host: rejecting event {message.EventId} from peer {message.Peer}, request {message.MessageId}.");
            TransportManager.Instance.SendEvent(message.Peer, Reference, Rejected, Array.Empty<byte>(), message.MessageId);
        }

        private void Disconnected(NetPeer peer) {
            respawning.Remove(peer);
            if (sources.Remove(peer, out var source)) source.Dispose();

            if (!admissions.Remove(peer, out var admission)) return;

            PlayerHandler.RemovePeer(peer, admission.Account);
        }

        public static void DisconnectPlayers() {
            foreach (var peer in instance.admissions.Keys.ToArray())
                TransportManager.Instance.Disconnect(peer);
        }

        private void Stopped(Exception reason) {
            if (ChunkGenerationDriver.Local?.Source is ClientSource source) source.Dispose();
            initialPlayerJson = null;

            lastJoinIndex = HostJoinIndex;
            foreach (var peer in admissions.Keys.ToArray()) {
                try { Disconnected(peer); }
                catch (Exception exception) { Debug.LogException(exception); }
            }

        }

    }
}
