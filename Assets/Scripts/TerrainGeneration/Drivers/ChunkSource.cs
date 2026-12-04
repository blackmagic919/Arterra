using System;
using System.Threading.Tasks;
using System.Threading;
using System.Collections.Generic;
using Arterra.Data.Entity;
using Arterra.Engine.Terrain;
using Unity.Mathematics;
using ChunkMapInfo = Arterra.Core.Storage.CPUMapManager.ChunkMapInfo;
using PendingMapSend = Arterra.Core.Storage.MapChangeAccumulator.PendingChangeFlusher.PendingSend;

namespace Arterra.Core.Storage {
    /// <summary>Supplies authoritative content/permissions. The driver owns generation and shared completion.</summary>
    public abstract class ChunkSource : IDisposable {
        public abstract Task<Chunk.ReadbackInfo> ReadAsync(int3 CCoord, CancellationToken token = default);

        public abstract Task<MapData[]> ReadVisualAsync(VisualChunkGenerationDriver.Subscription subscription);

        public virtual void ReleaseVisual(int3 CCoord, int depth, ulong allocationId) { }

        // Receives already-offloaded data. The caller owns disposal after every user finishes.
        public abstract Task ReleaseAsync(ChunkMapInfo chunk);

        public virtual Task InitializeEntitiesAsync(int3 CCoord, List<Entity> entities, CancellationToken token) =>
            EntityManager.InitializeChunkEntitiesAsync(entities, token);

        public virtual void Dispose() { }

        public abstract void EnterEntity(Entity entity);

        public abstract void LeaveEntity(Guid entityId);
        public virtual bool DefersMapChanges => false;

        public abstract void ReflectChunk(int3 CCoord, IReadOnlyDictionary<uint, MapData> changes);
        internal virtual void QueueMapChanges(PendingMapSend pending) => pending.Abandon();
    }

}
