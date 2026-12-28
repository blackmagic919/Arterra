using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Arterra.Configuration;
using Arterra.Core.Network;
using Arterra.Data.Material;
using Arterra.Data.Models;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Core.Storage {
    public static partial class CPUMapManager {
        /// <summary>
        /// A value-type view of a shared chunk allocation. Copies share progress, metadata, and subscribers.
        /// </summary>
        public struct ChunkMapInfo {
            // Dispatch only chunks with pending metadata work. Each chunk owns the cell indices and resources.
            private static readonly ConcurrentQueue<ChunkMapInfo> metadataUpdates = new();

            private sealed class MetadataRuntime {
                internal HashSet<uint> Pending;
                internal bool Queued;
                internal Dictionary<uint, List<IDisposable>> Resources;
            }

            public readonly int3 CCoord;
            public NativeArray<MapData> ChunkData;
            // Shared by struct copies and the offloaded owner; modified on the main thread.
            public readonly HashSet<Task> PendingWrites;
            public readonly HashSet<VisualChunkGenerationDriver.Subscription> VisualSubscriptions;
            public ChunkGenerationDriver.GenerationState Generation;
            public readonly int FlagIndex;
            public readonly int Offset;
            public readonly int Length;
            private readonly bool ownsMemory;
            public readonly ConcurrentDictionary<uint, MapMetadata> MapMetaData { get; }
            private MetadataRuntime metadataRuntime;

            public State MapProgress {
                readonly get => Generation == null ? State.Disposed : (State)Volatile.Read(ref Generation.mapProgress);
                set {
                    Volatile.Write(ref Generation.mapProgress, (int)value);
                    if (value == State.Finished && metadataRuntime != null) {
                        lock (metadataRuntime) ScheduleMetadataUpdate();
                    }
                }
            }
            public State EntityProgress {
                readonly get => Generation == null ? State.Disposed : (State)Volatile.Read(ref Generation.entityProgress);
                set => Volatile.Write(ref Generation.entityProgress, (int)value);
            }
            public readonly bool HasMap => MapProgress == State.Finished;
            public readonly Flags MapFlags => ChunkFlags[(uint)FlagIndex];
            // Dirty CPU data supersedes the retained generation map.
            public readonly bool HasGraphicsMap => Generation?.Pipeline?.IsReady == true && Generation.Pipeline.HasRetainedMap && MapFlags == Flags.Clean;
            public readonly bool HasEntities => EntityProgress == State.Finished;
            public readonly Task Ready => Generation.Ready;

            /// <summary>Installs a metadata snapshot. Null clears the entry.</summary>
            public readonly bool TryLoadMetaData(uint index, object value) {
                if (metadataRuntime == null || MapProgress == State.Disposed || index >= (uint)Length) return false;
                MapMetaData.TryGetValue(index, out var previous);
                var installed = MapMetadata.Normalize(value);
                InstallMetadata(index, previous, installed);
                if (previous.Count != 0 || installed.Count != 0) QueueMetadataPrime(index);
                return true;
            }

            /// <summary>Primes metadata on the authority's main thread and publishes the snapshot after removing the input.</summary>
            internal readonly bool TryPrimeAndInstallMetadata<TInput>(uint index, MapMetadata metadata) {
                if (metadataRuntime == null || !HasMap || index >= (uint)Length || !NetworkManager.IsActingServer) return false;
                MapMetaData.TryGetValue(index, out var previous);
                if (!PrimeMetadata(index, ref metadata)) return false;
                if (metadata.TryGet<TInput>(out _)) metadata = metadata.Remove<TInput>();

                InstallMetadata(index, previous, metadata);
                if (previous.Count != 0 || metadata.Count != 0) PublishMetadata(index, previous);
                return true;
            }

            internal readonly bool TryGetMetadata<T>(uint index, out T value) {
                value = default;
                return MapMetaData.TryGetValue(index, out var metadata) && metadata.TryGet(out value);
            }

            internal readonly bool TryGetOrCreateMetadata<T>(uint index, Func<T> factory, out T value) {
                MapMetaData.TryGetValue(index, out var previous);
                if (previous.TryGet(out value)) return true;
                if (!NetworkManager.IsActingServer) return false;
                value = factory();
                return TryWriteMetadata(index, previous, previous.Set(value));
            }

            internal readonly bool TrySetMetadata<T>(uint index, T value) {
                if (!NetworkManager.IsActingServer) return false;
                MapMetaData.TryGetValue(index, out var previous);
                if (value == null && !previous.TryGet<T>(out _)) return false;
                return TryWriteMetadata(index, previous, previous.Set(value));
            }

            private readonly bool TryWriteMetadata(uint index, MapMetadata previous, MapMetadata replacement) {
                if (!TryLoadMetaData(index, replacement)) return false;
                PublishMetadata(index, previous);
                return true;
            }

            internal readonly void ApplyMetadataUpdates(IReadOnlyDictionary<uint, object> changes) {
                if (!HasMap || Generation.Subscribers.Count == 0) return;
                foreach (var change in changes) TryLoadMetaData(change.Key, change.Value);
            }

            internal readonly void MarkMetadataDirty() {
                if (NetworkManager.IsActingServer) ChunkFlags[(uint)FlagIndex] = Flags.Dirty;
            }

            internal readonly void OnVoxelChanged(uint index, in MapData before, in MapData after) {
                if ((before.material != after.material || before.SolidDensity != after.SolidDensity) &&
                    MapMetaData.ContainsKey(index)) QueueMetadataPrime(index);
            }

            private readonly void InstallMetadata(uint index, MapMetadata previous, MapMetadata installed) {
                previous.TryGet(out MaterialInstance oldInstance);
                installed.TryGet(out MaterialInstance newInstance);

                // Keep the live material instance when its inventory is synchronized independently.
                if (oldInstance != null && newInstance != null && oldInstance.Id == newInstance.Id) {
                    installed = installed.Remove<MaterialInstance>().Set(oldInstance);
                    newInstance = oldInstance;
                }

                bool instanceChanged = !ReferenceEquals(oldInstance, newInstance);
                if (instanceChanged) oldInstance?.Dispose();

                if (installed.Count == 0) MapMetaData.TryRemove(index, out _);
                else MapMetaData[index] = installed;

                if (instanceChanged && newInstance != null) {
                    newInstance.Initialize();
                    MetadataInstalled?.Invoke(newInstance);
                }
            }

            private readonly void PublishMetadata(uint index, MapMetadata previous) {
                MarkMetadataDirty();
                MapMetaData.TryGetValue(index, out var entries);
                MapChanges.TrackMetadata(CCoord, index, entries.Count == 0 ? null : entries.Entries);
                bool hadModel = previous.TryGet(out ModelRenderInfo before);
                bool hasModel = entries.TryGet(out ModelRenderInfo after);
                if (hadModel != hasModel || (hasModel && before.Data != after.Data))
                    MapChanges.TrackChange(CCoord, index, ChunkData[Offset + (int)index]);
            }

            private readonly void QueueMetadataPrime(uint index) {
                if (metadataRuntime == null) return;
                lock (metadataRuntime) {
                    if (MapProgress == State.Disposed) return;
                    (metadataRuntime.Pending ??= new()).Add(index);
                    ScheduleMetadataUpdate();
                }
            }

            private readonly void ScheduleMetadataUpdate() {
                if (!HasMap || metadataRuntime.Queued || metadataRuntime.Pending is not { Count: > 0 }) return;
                metadataRuntime.Queued = true;
                metadataUpdates.Enqueue(this);
            }

            internal static void FlushPendingMetadata() {
                int count = metadataUpdates.Count;
                while (count-- > 0 && metadataUpdates.TryDequeue(out var chunk)) chunk.FlushMetadataPrimes();
            }

            // Placement and replication can change the voxel and its metadata separately. Read both together on the main thread.
            private readonly void FlushMetadataPrimes() {
                HashSet<uint> pending;
                lock (metadataRuntime) {
                    metadataRuntime.Queued = false;
                    if (!HasMap) return;
                    pending = metadataRuntime.Pending;
                    metadataRuntime.Pending = null;
                }
                if (pending == null) return;
                foreach (uint index in pending) {
                    MapMetaData.TryGetValue(index, out var metadata);
                    try { PrimeMetadata(index, ref metadata); }
                    catch (Exception error) { Debug.LogException(error); }
                }
            }

            private readonly bool PrimeMetadata(uint index, ref MapMetadata metadata) {
                CleanGeneratedMeta(index);
                if (metadata.Count == 0) return false;
                MapData voxel = ChunkData[Offset + (int)index];
                var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
                if (voxel.IsNull || !materials.Contains(voxel.material)) return false;

                int column = (int)index / mapChunkSize;
                int3 local = new(column / mapChunkSize, column % mapChunkSize, (int)index % mapChunkSize);
                var context = new MaterialMetaContext(CCoord * mapChunkSize + local, voxel);
                try {
                    materials.Retrieve(voxel.material).PrimeGeneratedMeta(context, ref metadata);
                } catch {
                    metadata.DetachResources(out var failedResources);
                    DisposeMetadataResources(failedResources);
                    throw;
                }
                metadata = metadata.DetachResources(out var resources);
                if (resources != null) (metadataRuntime.Resources ??= new())[index] = resources;
                return true;
            }

            private readonly void CleanGeneratedMeta(uint index) {
                if (metadataRuntime.Resources != null && metadataRuntime.Resources.Remove(index, out var resources))
                    DisposeMetadataResources(resources);
            }

            private readonly void ReleaseMetadata() {
                if (metadataRuntime == null) return;
                lock (metadataRuntime) metadataRuntime.Pending = null;
                if (metadataRuntime.Resources != null) {
                    foreach (var resources in metadataRuntime.Resources.Values) 
                        DisposeMetadataResources(resources);
                    metadataRuntime.Resources = null;
                }
                foreach (var metadata in MapMetaData.Values)
                    foreach (var entry in metadata.Entries)
                        if (entry.Value is MaterialInstance instance) instance.Dispose();
            }

            private static void DisposeMetadataResources(List<IDisposable> resources) {
                if (resources == null) return;
                foreach (var resource in resources) {
                    try { resource.Dispose(); }
                    catch (Exception error) { Debug.LogException(error); }
                }
            }

            public ChunkMapInfo(int3 CCoord, int flagIndex, int length, Allocator allocator = Allocator.Persistent,
                NativeArrayOptions options = NativeArrayOptions.UninitializedMemory) {
                this.CCoord = CCoord;
                this.ChunkData = new NativeArray<MapData>(length, allocator, options);
                this.FlagIndex = flagIndex;
                this.Offset = 0;
                this.Length = length;
                this.Generation = new ChunkGenerationDriver.GenerationState();
                this.MapMetaData = new();
                this.metadataRuntime = new();
                this.PendingWrites = new HashSet<Task>();
                this.VisualSubscriptions = new HashSet<VisualChunkGenerationDriver.Subscription>();
                this.ownsMemory = true;
            }

            /// <summary>A view of caller-owned native memory; disposing the view does not free its owner's array.</summary>
            public ChunkMapInfo(int3 CCoord, int flagIndex, NativeArray<MapData> chunkData, int length, int offset = 0) {
                if (!chunkData.IsCreated || offset < 0 || length < 0 || offset > chunkData.Length - length)
                    throw new ArgumentException("Invalid chunk data range.", nameof(chunkData));
                this.CCoord = CCoord;
                this.ChunkData = chunkData;
                this.FlagIndex = flagIndex;
                this.Offset = offset;
                this.Length = length;
                this.Generation = new ChunkGenerationDriver.GenerationState();
                this.MapMetaData = new();
                this.metadataRuntime = new();
                this.PendingWrites = new HashSet<Task>();
                this.VisualSubscriptions = new HashSet<VisualChunkGenerationDriver.Subscription>();
                this.ownsMemory = false;
            }

            internal readonly void CheckUnused() {
                if (Generation != null && (Generation.Subscribers.Count != 0 || (Ready != null && !Ready.IsCompleted)))
                    throw new InvalidOperationException("Cannot offload a chunk with subscribers or an outstanding load.");
            }

            /// <summary>Transfer CPU data without disposing it; invalidate existing views of the old record.</summary>
            public ChunkMapInfo Offload() {
                if (Generation == null || MapProgress == State.Disposed) { this = default; return default; }
                CheckUnused();
                ChunkMapInfo result = this;
                result.Generation = new ChunkGenerationDriver.GenerationState {
                    mapProgress = Generation.mapProgress, entityProgress = Generation.entityProgress
                };
                result.metadataRuntime = null;
                Volatile.Write(ref Generation.mapProgress, (int)State.Disposed);
                Volatile.Write(ref Generation.entityProgress, (int)State.Disposed);
                ReleaseMetadata();
                this = default;
                return result;
            }

            /// <summary>Dispose owned data and clear this view. Offloaded records have no GPU resources.</summary>
            public void Dispose() {
                if (Generation == null || MapProgress == State.Disposed) { this = default; return; }
                CheckUnused();
                MapProgress = State.Disposed;
                EntityProgress = State.Disposed;
                try {
                    ReleaseMetadata();
                    Generation.Entities?.Release(CCoord);
                    Generation.Pipeline?.Release();
                }
                finally {
                    if (ownsMemory && ChunkData.IsCreated) ChunkData.Dispose();
                    this = default;
                }
            }

            public enum Flags : byte { Clean = 0, Dirty = 1, Loaded = 2 }
            public enum State { Pending = 0, InProgress = 1, Finished = 2, Failed = 3, Disposed = 4 }
        }
    }
}
