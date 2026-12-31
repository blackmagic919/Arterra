using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arterra.Configuration;
using Arterra.Core.Network;
using Arterra.Data.Entity;
using Arterra.Engine.Terrain;
using Newtonsoft.Json;
using Unity.Mathematics;

namespace Arterra.Core.Storage {
    /// <summary>Requests authoritative chunks; canceled replies have no effect on local generation.</summary>
    public sealed class ClientSource : ChunkSource, ITransportEventListener {
        public override void ReflectChunk(int3 CCoord, IReadOnlyDictionary<uint, MapData> changes) =>
            ChunkGenerationDriver.Local?.ReflectChunk(CCoord, changes);

        private readonly Guid referenceId;
        private readonly CancellationTokenSource lifetime = new();
        private readonly Dictionary<int3, PendingChunk> pending = new();
        private readonly Dictionary<Guid, PendingEnter> pendingEnters = new();
        private bool disposed;

        public ClientSource(Guid playerId) {
            referenceId = NetworkSource.ReferenceFor(playerId);
            TransportManager.Instance.Register(referenceId, this);
        }

        public override async Task<Chunk.ReadbackInfo> ReadAsync(int3 CCoord, CancellationToken token = default) {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            var changes = new PendingChunk(token);
            pending.Add(CCoord, changes);
            Chunk.ReadbackInfo content = default;

            try {
                var transport = TransportManager.Instance;
                var response = await transport.RequestEventAsync(transport.Server, referenceId, NetworkSource.Generate,
                    Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(CCoord)), cancellation.Token,
                    responseReceived: reply => {
                        if (reply.EventId != NetworkSource.Content || cancellation.IsCancellationRequested) return;
                        // The full reply supersedes preceding deltas. Later deltas stay buffered until installation.
                        changes.MapChanges.Clear();
                        changes.MetadataChanges.Clear();
                        var transfer = JsonConvert.DeserializeObject<ChunkTransfer>(Encoding.UTF8.GetString(reply.Payload));
                        content = transfer.Read();
                    });

                cancellation.Token.ThrowIfCancellationRequested();
                if (response.EventId != NetworkSource.Content)
                    throw new IOException(Encoding.UTF8.GetString(response.Payload));

                return content;
            } catch {
                RemovePending(CCoord, changes);
                throw;
            }
        }

        public override async Task<MapData[]> ReadVisualAsync(VisualChunkGenerationDriver.Subscription subscription) {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(subscription.Token, lifetime.Token);
            var transport = TransportManager.Instance;
            var response = await transport.RequestEventAsync(transport.Server, referenceId, NetworkSource.GenerateVisual,
                Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(subscription.Request)), cancellation.Token,
                responseReceived: reply => {
                    if (reply.EventId == NetworkSource.VisualContent && subscription.Active)
                        subscription.Changes.Clear();
                });
            cancellation.Token.ThrowIfCancellationRequested();
            if (response.EventId != NetworkSource.VisualContent)
                throw new IOException(Encoding.UTF8.GetString(response.Payload));

            byte[] payload = response.Payload;
            var map = await Task.Run(() => {
                using var stream = new MemoryStream(payload);
                int size = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
                return ChunkMapCodec.Read(stream, size, 0, out _);
            }, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            return map;
        }

        public override void ReleaseVisual(int3 CCoord, int depth, ulong allocationId) {
            if (disposed) return;
            var transport = TransportManager.Instance;
            transport.SendEvent(transport.Server, referenceId, NetworkSource.ReleaseVisualChunk,
                Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new VisualChunkGenerationDriver.Request {
                    CCoord = CCoord, Depth = depth, Id = allocationId
                })));
        }

        public override Task InitializeEntitiesAsync(int3 CCoord, List<Entity> entities, CancellationToken token) {
            var completion = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.TryGetValue(CCoord, out var changes);

            EntityManager.AddHandlerEvent(() => {
                try {
                    token.ThrowIfCancellationRequested();
                    if (disposed) throw new OperationCanceledException();

                    // Generation has installed the full CPU map before invoking this method.
                    if (changes != null) {
                        CPUMapManager.ApplyMetadataUpdates(CCoord, changes.MetadataChanges);
                        ApplyMapChanges(CCoord, changes.MapChanges);
                    }

                    var merged = entities.ToDictionary(entity => entity.info.rtEntityId);
                    if (changes != null) foreach (var change in changes.Entities) {
                        if (change.Value == null) merged.Remove(change.Key);
                        else merged[change.Key] = change.Value;
                    }

                    completion.TrySetResult(EntityManager.InitializeChunkEntitiesAsync(merged.Values.ToList(), token));
                } catch (OperationCanceledException) { completion.TrySetCanceled(); }
                catch (Exception exception) { completion.TrySetException(exception); }
                finally { RemovePending(CCoord, changes); }
            });

            return completion.Task.Unwrap();
        }

        public void OnEvent(TransportEvent message) {
            if (disposed || message.Peer != TransportManager.Instance.Server) return;

            if (message.EventId == NetworkSource.MapChanges) {
                int size = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
                var updates = MapChangeAccumulator.DecodeChanges(message.Payload, size * size * size, out int3 CCoord, out var metadata);
                VisualChunkGenerationDriver.Local?.ReflectChunk(CCoord, updates);
                if (pending.TryGetValue(CCoord, out var loading)) {
                    if (loading.Token.IsCancellationRequested) return;
                    foreach (var update in updates) loading.MapChanges[update.Key] = update.Value;
                    foreach (var update in metadata) loading.MetadataChanges[update.CellIndex] = update.Value;
                } else {
                    var metadataChanges = new Dictionary<uint, object>();
                    foreach (var update in metadata) metadataChanges[update.CellIndex] = update.Value;
                    CPUMapManager.ApplyMetadataUpdates(CCoord, metadataChanges);
                    ApplyMapChanges(CCoord, updates);
                }
            } else if (message.EventId == NetworkSource.Enter) {
                var entity = JsonConvert.DeserializeObject<Registerable<Entity>>(Encoding.UTF8.GetString(message.Payload)).Value;

                int3 CCoord = EntityManager.GetChunkCoordinate(entity.position);

                if (pending.TryGetValue(CCoord, out var changes)) {
                    if (!changes.Token.IsCancellationRequested) changes.Entities[entity.info.rtEntityId] = entity;
                } else EnterEntity(entity);
            } else if (message.EventId == NetworkSource.Leave) {
                Guid entityId = new(message.Payload);
                foreach (var changes in pending.Values)
                    if (!changes.Token.IsCancellationRequested) changes.Entities[entityId] = null;

                LeaveEntity(entityId);
            }

            // Content is decoded by the original request's response callback, never by this listener.
        }

        private static void ApplyMapChanges(int3 CCoord, IReadOnlyDictionary<uint, MapData> changes) {
            if (!CPUMapManager.TryGetChunkInfo(CCoord, out var chunk) || !chunk.HasMap
                || chunk.Generation.Subscribers.Count == 0) return;

            int size = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            foreach (var change in changes) {
                int index = (int)change.Key;
                int3 MCoord = new(index / (size * size), index / size % size, index % size);
                // Use the same accumulator/local reflection path without triggering terrain simulation.
                CPUMapManager.ApplyMapUpdate(change.Value, CCoord * size + MCoord);
            }
        }

        public override void EnterEntity(Entity entity) {
            if (disposed) return;

            int3 CCoord = EntityManager.GetChunkCoordinate(entity.position);
            Guid entityId = entity.info.rtEntityId;
            if (!pendingEnters.TryGetValue(entityId, out var enter)) {
                enter = new PendingEnter();
                pendingEnters.Add(entityId, enter);
            }
            enter.Count++;
            var token = enter.Cancellation.Token;

            EntityManager.AddHandlerEvent(() => {
                if (token.IsCancellationRequested) return;

                if (CPUMapManager.TryGetChunkInfo(CCoord, out var chunk) && chunk.Generation.Subscribers.Count != 0)
                    EntityManager.DeserializeEntity(entity, Complete, OnError, token);
                else Complete();
            });

            void Complete() {
                if (token.IsCancellationRequested) return;
                if (--enter.Count != 0) return;
                pendingEnters.Remove(entityId);
                enter.Cancellation.Dispose();
            }

            void OnError(Exception error) {
                if (error is OperationCanceledException && token.IsCancellationRequested) return;
                Complete();
                ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        public override void LeaveEntity(Guid entityId) {
            // Deserialization has its own queue entry and can still be pending when Leave arrives.
            if (pendingEnters.Remove(entityId, out var enter)) enter.Cancel();

            EntityManager.AddHandlerEvent(() => {
                if (disposed) return;

                if (EntityManager.TryGetEntity(entityId, out var entity) && !entity.IsOwner)
                    EntityManager.ReleaseE(entityId);
            });
        }

        public override Task ReleaseAsync(CPUMapManager.ChunkMapInfo chunk) {
            if (pending.TryGetValue(chunk.CCoord, out var changes) && changes.Token.IsCancellationRequested)
                pending.Remove(chunk.CCoord);

            return EntityManager.ReleaseChunkEntitiesAsync(chunk.CCoord, save: false);
        }

        private void RemovePending(int3 CCoord, PendingChunk loading) {
            if (pending.TryGetValue(CCoord, out var current) && ReferenceEquals(current, loading))
                pending.Remove(CCoord);
        }

        public override void Dispose() {
            if (disposed) return;

            disposed = true;
            lifetime.Cancel();

            TransportManager.Instance.Unregister(referenceId, this);
            pending.Clear();
            foreach (var enter in pendingEnters.Values)
                enter.Cancel();
            pendingEnters.Clear();
            lifetime.Dispose();
        }

        private sealed class PendingEnter {
            public readonly CancellationTokenSource Cancellation = new();
            public int Count;

            public void Cancel() {
                Cancellation.Cancel();
                Cancellation.Dispose();
            }
        }

        private sealed class PendingChunk {
            public readonly CancellationToken Token;
            public readonly Dictionary<Guid, Entity> Entities = new();
            public readonly Dictionary<uint, MapData> MapChanges = new();
            public readonly Dictionary<uint, object> MetadataChanges = new();

            public PendingChunk(CancellationToken token) => Token = token;
        }
    }
}
