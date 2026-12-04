using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Arterra.Core.Network;
using Unity.Mathematics;

namespace Arterra.Core.Storage {
    public class MapChangeAccumulator {
        public readonly Dictionary<int3, PendingChangeFlusher> PendingChanges = new();

        public void AddChunk(int3 CCoord) {
            if (!PendingChanges.TryAdd(CCoord, new PendingChangeFlusher(CCoord))) return;
            // Border edits can affect local neighbors even in a remote-only chunk.
            if (ChunkGenerationDriver.Local != null) AddSource(CCoord, ChunkGenerationDriver.Local.Source);
        }

        public void AddSource(int3 CCoord, ChunkSource source, bool visualOnly = false) {
            if (PendingChanges.TryGetValue(CCoord, out var flusher))
                flusher.AddSource(source, visualOnly);
        }

        public void RemoveSource(int3 CCoord, ChunkSource source, bool visualOnly = false) {
            if (PendingChanges.TryGetValue(CCoord, out var flusher))
                flusher.RemoveSource(source, visualOnly);
        }

        public void RemoveChunk(CPUMapManager.ChunkMapInfo chunk) {
            if (!PendingChanges.Remove(chunk.CCoord, out var flusher)) return;
            // Visual subscribers outlive the CPU allocation. Deferred encoders retain this flusher
            // until its final edits are captured; clearing it here would silently drop those edits.
            flusher.FlushChanges();
        }

        public void Clear() {
            foreach (var flusher in PendingChanges.Values) flusher.Clear();
            PendingChanges.Clear();
        }

        public struct MetadataChange {
            public uint CellIndex;
            public object Value;
        }

        public void TrackMetadata(int3 CCoord, uint index, object value) {
            if (!TransportManager.Instance.IsRunning) return;
            if (PendingChanges.TryGetValue(CCoord, out var flusher))
                flusher.RegisterMetadata(index, value);
        }

        // Producers copy values into a queue. The flush and send paths share only per-chunk batch state.
        public void TrackChange(int3 CCoord, uint MCoord, MapData data) {
            if (PendingChanges.TryGetValue(CCoord, out var flusher))
                flusher.Register(MCoord, data);
        }

        public void FlushChangesTick() {
            foreach (var flusher in PendingChanges.Values)
                flusher.FlushChanges();
        }

        // The voxel section stays binary: coordinate, count, then eight bytes per cell.
        // Only messages containing metadata have a trailing JSON array.
        public static Dictionary<uint, MapData> DecodeChanges(byte[] bytes, int cellCount,
            out int3 CCoord, out MetadataChange[] metadata) {
            if (bytes.Length < 16) throw new InvalidDataException("Invalid chunk map update length.");

            CCoord = new int3(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4)));
            int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12, 4));
            if (count < 0 || count > cellCount || count > (bytes.Length - 16) / 8)
                throw new InvalidDataException("Invalid chunk map update count.");

            int end = 16 + count * 8;
            var changes = new Dictionary<uint, MapData>();
            for (int offset = 16; offset < end; offset += 8) {
                uint index = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
                if (index >= cellCount) throw new InvalidDataException("Chunk map update index is out of bounds.");
                changes[index] = new MapData { data = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4, 4)) };
            }

            metadata = end == bytes.Length ? Array.Empty<MetadataChange>()
                : JsonConvert.DeserializeObject<MetadataChange[]>(Encoding.UTF8.GetString(bytes, end, bytes.Length - end));
            if (metadata == null) throw new InvalidDataException("Invalid chunk metadata update.");
            foreach (var change in metadata)
                if (change.CellIndex >= cellCount) throw new InvalidDataException("Chunk metadata index is out of bounds.");
            return changes;
        }

        // Reference type: deferred callbacks and the chunk dictionary must share the same state.
        public sealed class PendingChangeFlusher {
            private readonly int3 CCoord;
            private readonly object batchLock = new();
            private readonly ConcurrentQueue<(uint coord, MapData data)> pendingChanges = new();
            private readonly Dictionary<uint, Change<MapData>> activeChanges = new();
            private readonly ConcurrentQueue<(uint index, byte[] bytes)> pendingMetadata = new();
            private readonly Dictionary<uint, Change<byte[]>> activeMetadata = new();
            private readonly Dictionary<ChunkSource, (int Total, int Real)> subscriberCounts = new();
            private readonly Dictionary<ChunkSource, int?> sources = new();
            private readonly Dictionary<int, ChunkSource> pendingSends = new();
            private readonly HashSet<int> AnsweredWindow = new();
            private int NextSendGen;
            private int AnsweredGen;

            public PendingChangeFlusher(int3 CCoord) => this.CCoord = CCoord;

            public void Register(uint MCoord, MapData data) => pendingChanges.Enqueue((MCoord, data));

            public void RegisterMetadata(uint index, object value) {
                // Capture at the mutation site; deferred transport must never serialize a live inventory.
                byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new MetadataChange {
                    CellIndex = index, Value = value
                }));
                pendingMetadata.Enqueue((index, bytes));
            }

            public void AddSource(ChunkSource source, bool visualOnly = false) {
                lock (batchLock) {
                    subscriberCounts.TryGetValue(source, out var counts);
                    subscriberCounts[source] = (counts.Total + 1, counts.Real + (visualOnly ? 0 : 1));
                    if (counts.Total == 0 && source.DefersMapChanges) sources.Add(source, null);
                }
            }

            public void RemoveSource(ChunkSource source, bool visualOnly = false) {
                lock (batchLock) {
                    if (!subscriberCounts.TryGetValue(source, out var counts)) return;
                    if (counts.Total > 1) {
                        subscriberCounts[source] = (counts.Total - 1, counts.Real - (visualOnly ? 0 : 1));
                        return;
                    }
                    subscriberCounts.Remove(source);
                    if (sources.TryGetValue(source, out var generation) && generation.HasValue)
                        CompleteGeneration(generation.Value);
                    sources.Remove(source);
                }
            }

            public void FlushChanges() {
                if (pendingChanges.IsEmpty && pendingMetadata.IsEmpty) return;

                List<(ChunkSource Source, int Generation)> sends = null;
                Dictionary<uint, MapData> changes;
                lock (batchLock) {
                    // Reserve every recipient before exposing the new batch to the worker.
                    foreach (var pair in sources) {
                        if (pair.Value.HasValue) continue;
                        sends ??= new();
                        sends.Add((pair.Key, NextSendGen));
                        NextSendGen = unchecked(NextSendGen + 1);
                    }
                    if (sends != null) foreach (var send in sends) {
                        sources[send.Source] = send.Generation;
                        pendingSends.Add(send.Generation, send.Source);
                    }
                    changes = DrainPendingEvents();
                }

                int queued = 0;
                try {
                    if (changes.Count != 0) foreach (var source in subscriberCounts.Keys) {
                        if (!source.DefersMapChanges) source.ReflectChunk(CCoord, changes);
                    }
                    if (sends == null) return;
                    for (; queued < sends.Count; queued++) {
                        var send = sends[queued];
                        send.Source.QueueMapChanges(new PendingSend(this, send.Generation));
                    }
                } finally {
                    if (sends != null && queued < sends.Count) lock (batchLock) {
                        for (; queued < sends.Count; queued++) CompleteGeneration(sends[queued].Generation);
                    }
                }
            }

            private Dictionary<uint, MapData> DrainPendingEvents() {
                var changes = new Dictionary<uint, MapData>();
                // The latest reserved send must capture these values before they can be retired.
                int generation = unchecked(NextSendGen - 1);
                while (pendingChanges.TryDequeue(out var change)) {
                    changes[change.coord] = change.data;
                    if (sources.Count != 0) {
                        activeChanges[change.coord] = new Change<MapData> {
                            data = change.data,
                            generation = generation
                        };
                    }
                }
                while (pendingMetadata.TryDequeue(out var change)) {
                    if (sources.Count != 0)
                        activeMetadata[change.index] = new Change<byte[]> { 
                            data = change.bytes,
                            generation = generation
                        };
                }
                return changes;
            }

            // Call with batchLock held. The next flush may reserve this recipient once a batch is captured.
            private void CompleteGeneration(int generation) {
                if (!pendingSends.Remove(generation, out var source)) return;
                sources[source] = null;
                AnsweredWindow.Add(generation);
                if (!TryAdvanceGeneration()) return;

                foreach (var coord in new List<uint>(activeChanges.Keys)) {
                    if (Before(activeChanges[coord].generation, AnsweredGen))
                        activeChanges.Remove(coord);
                }
                foreach (var index in new List<uint>(activeMetadata.Keys)) {
                    if (Before(activeMetadata[index].generation, AnsweredGen))
                        activeMetadata.Remove(index);
                }
            }

            private bool TryAdvanceGeneration() {
                int startingGen = AnsweredGen;
                while (AnsweredWindow.Remove(AnsweredGen))
                    AnsweredGen = unchecked(AnsweredGen + 1);
                return startingGen != AnsweredGen;
            }

            public void Clear() {
                lock (batchLock) {
                    pendingSends.Clear();
                    sources.Clear();
                    subscriberCounts.Clear();
                    activeChanges.Clear();
                    activeMetadata.Clear();
                    AnsweredWindow.Clear();
                    AnsweredGen = NextSendGen;
                    while (pendingMetadata.TryDequeue(out _)) { }
                    while (pendingChanges.TryDequeue(out _)) { }
                }
            }

            internal sealed class PendingSend {
                private readonly PendingChangeFlusher owner;
                private readonly int generation;
                private Batch batch;

                internal PendingSend(PendingChangeFlusher owner, int generation) {
                    this.owner = owner;
                    this.generation = generation;
                }

                public void Freeze() => Capture();

                public byte[] Encode() => Capture().Encode(owner.CCoord);

                public void Abandon() {
                    lock (owner.batchLock) owner.CompleteGeneration(generation);
                }

                private Batch Capture() {
                    lock (owner.batchLock) {
                        if (batch != null) return batch;
                        var voxels = new List<KeyValuePair<uint, MapData>>();
                        var metadata = new List<byte[]>();
                        if (owner.pendingSends.TryGetValue(generation, out var source)) {
                            foreach (var change in owner.activeChanges)
                                if (!Before(change.Value.generation, generation))
                                    voxels.Add(new(change.Key, change.Value.data));

                            // Unity publishes the subscription counts. The worker never inspects live chunks.
                            if (owner.subscriberCounts[source].Real != 0) {
                                foreach (var change in owner.activeMetadata.Values)
                                    if (!Before(change.generation, generation))
                                        metadata.Add(change.data);
                            }
                            owner.CompleteGeneration(generation);
                        }
                        return batch = new Batch(voxels, metadata);
                    }
                }
            }

            private sealed class Batch {
                private readonly List<KeyValuePair<uint, MapData>> voxels;
                private readonly List<byte[]> metadata;

                public Batch(List<KeyValuePair<uint, MapData>> voxels, List<byte[]> metadata) {
                    this.voxels = voxels;
                    this.metadata = metadata;
                }

                public byte[] Encode(int3 coord) {
                    using var json = new MemoryStream();
                    foreach (byte[] entry in metadata) {
                        json.WriteByte(json.Length == 0 ? (byte)'[' : (byte)',');
                        json.Write(entry, 0, entry.Length);
                    }
                    if (json.Length != 0) json.WriteByte((byte)']');

                    byte[] bytes = new byte[checked(16 + voxels.Count * 8 + (int)json.Length)];
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0, 4), coord.x);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), coord.y);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8, 4), coord.z);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12, 4), voxels.Count);
                    int offset = 16;
                    foreach (var voxel in voxels) {
                        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), voxel.Key);
                        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 4, 4), voxel.Value.data);
                        offset += 8;
                    }
                    json.Position = 0;
                    json.Read(bytes, offset, (int)json.Length);
                    return bytes;
                }
            }

            private static bool Before(int left, int right) => unchecked(left - right) < 0;

            private struct Change<T> {
                public T data;
                public int generation;
            }
        }
    }
}
