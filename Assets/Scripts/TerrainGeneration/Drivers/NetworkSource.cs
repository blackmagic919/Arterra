using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.IO;
using Arterra.Configuration;
using Arterra.Core.Network;
using Arterra.Data.Entity;
using Arterra.Engine.Terrain;
using Newtonsoft.Json;
using Unity.Mathematics;
using LiteNetLib;
using UnityEngine;
using PendingMapSend = Arterra.Core.Storage.MapChangeAccumulator.PendingChangeFlusher.PendingSend;

namespace Arterra.Core.Storage {
    /// <summary>One remote player's server-side driver. Requests allocate server-local shared chunks.</summary>
    public sealed class NetworkSource : LocalChunkSource, ITransportEventListener, IChunkConsumer {
        internal const ushort Generate = 1, Content = 2, Enter = 3, Leave = 4, Failed = 5, MapChanges = 6, GenerateVisual = 7, VisualContent = 8, ReleaseVisualChunk = 9;
        public override bool DefersMapChanges => true;

        private readonly NetPeer peer;
        private readonly Guid referenceId;
        private readonly ChunkGenerationDriver driver;
        private readonly VisualChunkGenerationDriver visualDriver;
        private readonly ConcurrentDictionary<PendingMapSend, byte> pendingMapSends = new();
        private bool disposed;

        internal static Guid ReferenceFor(Guid playerId) =>
            NetworkReferenceId.ForEntity(playerId, NetworkReferenceId.FromName("ChunkSource"));

        public NetworkSource(NetPeer peer, Guid playerId) {
            this.peer = peer;
            referenceId = ReferenceFor(playerId);
            driver = new ChunkGenerationDriver(CPUMapManager.numChunksAxis, this);
            visualDriver = new VisualChunkGenerationDriver(this);

            TransportManager.Instance.Register(referenceId, this);
        }

        public void OnEvent(TransportEvent message) {
            if (disposed || message.Peer != peer) return;

            if (message.EventId == Generate) GenerateAsync(message);
            else if (message.EventId == GenerateVisual) GenerateVisualAsync(message);
            else if (message.EventId == ReleaseVisualChunk) {
                var release = JsonConvert.DeserializeObject<VisualChunkGenerationDriver.Request>(Encoding.UTF8.GetString(message.Payload));
                visualDriver.Release(release.CCoord, release.Depth, release.Id);
            }
        }

        private async void GenerateVisualAsync(TransportEvent request) {
            try {
                var input = JsonConvert.DeserializeObject<VisualChunkGenerationDriver.Request>(Encoding.UTF8.GetString(request.Payload));
                var subscription = visualDriver.Allocate(this, input.CCoord, input.Depth, input.Id);
                var map = await ReadVisualAsync(subscription);
                if (disposed || !subscription.Active) return;

                var transport = TransportManager.Instance;
                FreezePendingMapSends();
                transport.SendEvent(peer, referenceId, VisualContent, () => {
                    using var stream = new MemoryStream();
                    ChunkMapCodec.Write(stream, map);
                    return stream.ToArray();
                }, request.MessageId, token: subscription.Token, failureEventId: Failed);
            } catch (OperationCanceledException) { }
            catch (Exception exception) {
                if (disposed) return;
                Debug.LogException(exception);
                TransportManager.Instance.SendEvent(peer, referenceId, Failed,
                    Encoding.UTF8.GetBytes(exception.Message), request.MessageId);
            }
        }

        private async void GenerateAsync(TransportEvent request) {
            try {
                int3 CCoord = JsonConvert.DeserializeObject<int3>(Encoding.UTF8.GetString(request.Payload));
                var subscription = driver.Allocate(this, CCoord);
                await subscription.Ready;
                if (disposed || !subscription.Active) return;

                // Capture anew for every request, including requests for an already loaded chunk.
                var transfer = ChunkTransfer.Capture(subscription.Chunk);
                FreezePendingMapSends();
                TransportManager.Instance.SendEvent(peer, referenceId, Content, transfer.Encode,
                    request.MessageId, failureEventId: Failed);
            } catch (Exception exception) {
                if (disposed) return;

                Debug.LogException(exception);
                TransportManager.Instance.SendEvent(peer, referenceId, Failed,
                    Encoding.UTF8.GetBytes(exception.Message), request.MessageId);
            }
        }

        public override void EnterEntity(Entity entity) {
            if (disposed) return;

            TransportManager.Instance.SendToSubscriber(peer, referenceId, Enter,
                Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new Registerable<Entity>(entity))));
        }

        public override void LeaveEntity(Guid entityId) {
            if (disposed) return;

            TransportManager.Instance.SendToSubscriber(peer, referenceId, Leave, entityId.ToByteArray());
        }

        void IChunkConsumer.ReflectChunk() { }

        private void FreezePendingMapSends() {
            // Older queued deltas must stop collecting edits at the snapshot boundary.
            foreach (var pending in pendingMapSends.Keys) pending.Freeze();
        }

        internal override void QueueMapChanges(PendingMapSend pending) {
            if (disposed) { pending.Abandon(); return; }

            pendingMapSends.TryAdd(pending, 0);
            try {
                TransportManager.Instance.SendToSubscriber(peer, referenceId, MapChanges, Encode, abandoned: Abandon);
            } catch {
                Abandon();
                throw;
            }

            byte[] Encode() {
                try { return pending.Encode(); }
                finally { pendingMapSends.TryRemove(pending, out _); }
            }

            void Abandon() {
                pending.Abandon();
                pendingMapSends.TryRemove(pending, out _);
            }
        }

        public override void Dispose() {
            if (disposed) return;

            disposed = true;

            TransportManager.Instance.Unregister(referenceId, this);
            visualDriver.Dispose();
            driver.Release();
        }
    }
}
