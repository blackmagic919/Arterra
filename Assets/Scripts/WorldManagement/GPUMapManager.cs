using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Engine.Rendering;
using Arterra.Engine.Terrain;
using Arterra.Utils;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Core.Storage {
    public static class GPUMapManager {
        private struct Slot {
            internal Map Owner;
            internal PublicationGroup Replacement;
            internal int Coverage;
            internal int3 Coordinate;
            internal int Depth;
            internal int3 Start;
            internal int3 End;
        }

        internal sealed class StagedMap {
            internal GraphicsResourceContext Context;
            internal uint Address;
            internal Input Input;
            internal bool Ready; // Rendering may record a consumer for this source.
        }

        internal sealed class Map {
            internal readonly int3 CCoord;
            internal readonly int Depth;
            internal volatile bool NeedsUpdate;
            internal bool Active = true;
            internal bool MeshCollected;
            internal StagedMap Staging;
            internal Target Pending;
            internal int Slot;

            internal Map(int3 coordinate, int depth) {
                CCoord = coordinate;
                Depth = depth;
            }
        }

        internal readonly struct Input {
            internal readonly ComputeBuffer Buffer;
            internal readonly int Offset;
            internal readonly bool Padded;
            internal readonly bool Packed;

            internal Input(ComputeBuffer buffer, int offset, bool padded, bool packed) {
                Buffer = buffer;
                Offset = offset;
                Padded = padded;
                Packed = packed;
            }
        }

        internal sealed class Target {
            internal readonly Map Map;
            internal readonly int3 Start;
            internal readonly int3 End;
            internal readonly Dictionary<int, int> Outgoing = new();
            internal PublicationGroup Group;

            internal Target(Map map, int3 start, int3 end) {
                Map = map;
                Start = start;
                End = end;
            }
        }

        internal sealed class PublicationGroup {
            internal readonly List<Target> Targets = new();
            internal readonly Dictionary<int, int> Outgoing = new();
            internal int Version;
        }

        private static Dictionary<(int3 Coordinate, int Depth), Map> maps;
        private static PriorityQueue<(PublicationGroup Group, int Version), int> readyGroups;
        private static int[] cells;
        private static Slot[] slots;
        private static Stack<int> freeSlots;
        private static int generatingVisuals;
        private static HashSet<StagedMap> retiredStaging;
        private static ComputeShader replace;
        private static ComputeShader transcribe;
        private static ComputeShader applyEdits;
        private static int capacity;
        private static int stagingCount;
        private static int points;
        private static int paddedPoints;
        private static int mapWords;
        private static int mapChunkSize;
        private static int windowAxis;
        public static int numChunksRadius;
        public static bool initialized { get; private set; }
        internal static RegionMapStorage Storage { get; private set; }
        public static ComputeBuffer Address { get; private set; }

        public static void Initialize() {
            Release();
            var settings = Config.CURRENT.Quality.Terrain.value;
            mapChunkSize = settings.mapChunkSize;
            int diameter = OctreeTerrain.BalancedOctree.GetChunkAxisSpan(settings.MaxDepth, settings.Balance,
                settings.MinChunkRadius, mapChunkSize, depth: 0)
                + 2 * settings.MapExtendDist;
            numChunksRadius = (diameter + diameter % 2) / 2;
            windowAxis = 2 * numChunksRadius + 1;
            points = mapChunkSize * mapChunkSize * mapChunkSize;
            int paddedAxis = mapChunkSize + 3;
            paddedPoints = paddedAxis * paddedAxis * paddedAxis;
            mapWords = points + 9 * paddedAxis * paddedAxis;
            int slotWords = mapWords + LightBaker.GetLightMapLength();
            capacity = OctreeTerrain.BalancedOctree.GetMaxLeafCount(settings.MaxDepth, settings.Balance,
                settings.MinChunkRadius, mapChunkSize, cacheRadius: numChunksRadius) + 1; // The rotating publication slot.
            int keys = checked(windowAxis * windowAxis * windowAxis);
            cells = new int[keys];
            slots = new Slot[capacity + 1];
            freeSlots = new Stack<int>(capacity);
            generatingVisuals = 0;
            for (int slot = capacity; slot > 0; slot--) freeSlots.Push(slot);
            retiredStaging = new();
            maps = new();
            readyGroups = new();
            stagingCount = 0;

            replace = Resources.Load<ComputeShader>("Compute/MapData/ReplaceDictChunk");
            transcribe = Resources.Load<ComputeShader>("Compute/MapData/TranscribeMapInfo");
            applyEdits = Resources.Load<ComputeShader>("Compute/MapData/MultiMapTranscriber");
            try {
                Storage = new RegionMapStorage(GraphicsRendering, capacity, slotWords, SystemInfo.maxGraphicsBufferSize);
                Address = new ComputeBuffer(keys * 5, sizeof(uint), ComputeBufferType.Structured) { name = "Terrain map lookup" };
                GraphicsRendering.SetBufferData(Address, new uint[keys * 5]);
                Storage.BindGlobalReads(ShaderIDProps.BakedLightChunkInfoBuffer);
            } catch {
                Release();
                throw;
            }
            Shader.SetGlobalFloat(ShaderIDProps.WorldLerpScale, settings.lerpScale);
            Shader.SetGlobalInteger(ShaderIDProps.WorldMapChunkSize, mapChunkSize);
            Shader.SetGlobalInteger(ShaderIDProps.ChunkMapNumChunksPerAxis, windowAxis);
            initialized = true;
        }

        public static void Release() {
            // World shutdown drains both graphics contexts before releasing the cache.
            if (maps != null) {
                foreach (var map in maps.Values) {
                    map.Active = false;
                    map.Pending = null;
                    if (map.Staging != null) map.Staging.Context.Memory.ReleaseMemory(map.Staging.Address);
                }
                foreach (var retired in retiredStaging)
                    retired.Context.Memory.ReleaseMemory(retired.Address);
            }
            maps = null;
            readyGroups = null;
            cells = null;
            slots = null;
            freeSlots = null;
            generatingVisuals = 0;
            retiredStaging = null;
            Storage?.ClearGlobalReads(ShaderIDProps.BakedLightChunkInfoBuffer);
            Storage?.Dispose();
            Address?.Release();
            Storage = null;
            Address = null;
            initialized = false;
            Shader.SetGlobalFloat(ShaderIDProps.WorldLerpScale, 0f);
            Shader.SetGlobalInteger(ShaderIDProps.WorldMapChunkSize, 0);
            Shader.SetGlobalInteger(ShaderIDProps.ChunkMapNumChunksPerAxis, 0);
        }

        public static bool IsChunkRegisterable(int3 origin, int depth) {
            GetCoverage(origin, depth, out var start, out var end);
            return math.all(start < end);
        }

        internal static bool CanStage(int3 coordinate, int depth) {
            if (!initialized) return false;
            int reserved = stagingCount + generatingVisuals;
            if (reserved < capacity - 1) return true;
            if (reserved < capacity) {
                // Keep one source allocation available for a reclaiming replacement.
                GetCoverage(coordinate, depth, out var start, out var end);
                var hitCounts = new Dictionary<int, int>();
                CountCoverage(start, end, hitCounts);
                foreach (var hit in hitCounts)
                    if (hit.Value == slots[hit.Key].Coverage) return true;
            }
            ReclaimStagingOnDemand();
            return false;
        }

        internal static bool CanStageEdits(Map map) => initialized && map?.Active == true &&
            (map.Staging != null ? map.Staging.Ready : CanStage(map.CCoord, map.Depth));

        internal static bool CanBeginVisualMap(int3 coordinate, int depth) {
            if (!initialized) return false;
            if (IsChunkRegisterable(coordinate, depth)) return CanStage(coordinate, depth);
            if (stagingCount + generatingVisuals < capacity + 1) return true;
            ReclaimStagingOnDemand();
            return false;
        }

        internal static void BeginVisualMap() => generatingVisuals++;

        internal static void EndVisualMap() {
            if (initialized) generatingVisuals--;
        }

        internal static Map Stage(int3 coordinate, int depth, ComputeBuffer source, int sourceOffset, bool padded,
            MapData[] edits = null) {
            var key = (coordinate, depth);
            if (!maps.TryGetValue(key, out var map)) map = new Map(coordinate, depth);
            StoreStage(map, new Input(source, sourceOffset, padded, false),
                padded ? paddedPoints : points, edits, GraphicsGeneration);
            maps[key] = map;
            MarkStaged(map);
            return map;
        }

        internal static bool StageRealUpdate(Map map, NativeArray<MapData> data, int offset, int count) {
            if (map?.Active != true || map.Staging?.Ready == false) return false;
            var commands = GraphicsRendering;
            commands.SetBufferData(commands.Work.Transfer, data, offset, 0, count);
            if (map.Staging is StagedMap staging) {
                var input = staging.Input;
                if (!commands.Work.CopyBuffer(commands.Work.Transfer, input.Buffer, 0, input.Offset, points, graphicsContext: commands))
                    throw new InvalidOperationException("Could not update the staged real map.");
            } else {
                StoreStage(map, new Input(commands.Work.Transfer, 0, false, false), points, null, commands);
            }
            MarkStaged(map);
            return true;
        }

        internal static bool StageEdits(Map map, MapData[] edits) {
            if (!TryGetInput(map, out var input)) return false;
            if (map.Staging != null) {
                ApplyEdits(GraphicsRendering, input.Buffer, input.Offset, input.Padded, edits);
            } else {
                int count = input.Packed ? mapWords : input.Padded ? paddedPoints : points;
                StoreStage(map, input, count, edits, GraphicsRendering);
            }
            MarkStaged(map);
            return true;
        }

        internal static void ReleaseTransient(Map map) {
            if (map?.Active != true) return;
            map.MeshCollected = true;
            if (map.Staging == null || IsChunkRegisterable(map.CCoord, map.Depth)) return;
            RemoveTarget(map.Pending);
            RetireStaging(map);
        }

        internal static void ReleaseMap(Map map) {
            if (maps == null || map?.Active != true) return;
            var key = (map.CCoord, map.Depth);
            if (!maps.TryGetValue(key, out var current) || !ReferenceEquals(current, map)) return;
            map.Active = false;
            maps.Remove(key);
            RemoveTarget(map.Pending);
            bool freedSlot = DetachSlot(map);
            RetireStaging(map);
            if (freedSlot) PublishPending();
        }

        internal static bool TryGetMeshSource(int3 origin, int depth, out Input input) {
            input = default;
            return maps.TryGetValue((origin / mapChunkSize, depth), out var map) && TryGetInput(map, out input);
        }

        internal static bool HasInput(Map map) => initialized && map?.Active == true && (map.Staging != null || map.Slot != 0);

        internal static bool TryGetInput(Map map, out Input input) {
            input = default;
            if (!initialized || map?.Active != true) return false;
            var staging = map.Staging;
            if (staging != null) {
                if (!staging.Ready) return false;
                input = staging.Input;
                return true;
            }
            if (map.Slot == 0) return false;
            var buffer = Storage.GetBuffer(map.Slot, out int offset);
            input = new Input(buffer, offset, false, true);
            return true;
        }

        public static void SetDensitySampleData(ComputeShader shader, int kernel = 0) {
            if (!initialized) return;
            GraphicsRendering.SetBuffer(shader, kernel, ShaderIDProps.ChunkAddressDict, Address);
            Storage.BindReads(GraphicsRendering, shader, kernel, ShaderIDProps.ChunkInfoBuffer);
        }

        public static void SetDensitySampleData(Material material) {
            if (!initialized) return;
            material.SetBuffer(ShaderIDProps.ChunkAddressDict, Address);
            Storage.BindReads(material, ShaderIDProps.ChunkInfoBuffer);
        }

        public static int HashCoord(int3 coord) => HashCoord(coord, windowAxis);

        internal static int HashCoord(int3 coord, int axis) {
            int3 hash = ((coord % axis) + axis) % axis;
            return CustomUtility.indexFromCoord(hash, axis);
        }

        private static void PublishPending(Map ready = null) {
            if (ready != null) {
                var group = ready.Pending?.Group ?? TrackTarget(ready, supersede: true);
                if (group != null) {
                    if (InputsChanged(group)) RebuildGroup(group);
                    else QueueIfComplete(group);
                }
            }
            if (readyGroups.Count == 0) return;

            List<StagedMap> readers = new();
            List<(PublicationGroup Group, int Version, int Growth)> blocked = null;
            try {
                while (readyGroups.Count != 0) {
                    bool published = false;
                    while (readyGroups.TryDequeue(out var entry, out int growth)) {
                        var group = entry.Group;
                        if (entry.Version != group.Version) continue;

                        if (InputsChanged(group)) {
                            RebuildGroup(group);
                            continue;
                        }
                        if (!TryFit(group, growth, out int wrappedVictim)) {
                            blocked ??= new();
                            blocked.Add((group, entry.Version, growth));
                            continue;
                        }
                        if (entry.Version != group.Version) continue;

                        UnlinkGroup(group);
                        Publish(group, wrappedVictim, readers);
                        group.Targets.Clear();
                        group.Outgoing.Clear();
                        published = true;
                    }

                    if (blocked == null || blocked.Count == 0) break;
                    foreach (var retry in blocked) {
                        if (retry.Version == retry.Group.Version)
                            readyGroups.Enqueue((retry.Group, retry.Version), retry.Growth);
                    }
                    blocked.Clear();
                    if (!published) break;
                }
            } finally {
                if (readers.Count != 0) ReleaseAfterRendering(readers, retiredStaging);
            }
        }

        private static bool CanTrackTarget(Map map) =>
            map.Active && !map.NeedsUpdate && map.Staging?.Ready == true;

        private static bool InputsChanged(PublicationGroup group) =>
            group.Targets.Exists(target => !CanTrackTarget(target.Map) || !MatchesRegistration(target));

        private static bool MatchesRegistration(Target target) {
            GetCoverage(target.Map.CCoord, target.Map.Depth, out var start, out var end);
            return target.Start.Equals(start) && target.End.Equals(end);
        }

        private static PublicationGroup TrackTarget(Map map, bool supersede = false) {
            if (!CanTrackTarget(map)) return null;
            GetCoverage(map.CCoord, map.Depth, out var start, out var end);
            if (math.any(start >= end)) return null;

            var target = new Target(map, start, end);
            FindOutgoing(target);
            if (target.Outgoing.Count != 0) {
                Visit(start, end, coordinate => {
                    int slot = cells[HashCoord(coordinate)];
                    if (target.Outgoing.TryGetValue(slot, out int hits)) target.Outgoing[slot] = hits + 1;
                });
            }
            return LinkTarget(target, supersede);
        }

        private static void FindOutgoing(Target target) {
            var origin = target.Map.CCoord;
            var end = origin + (1 << target.Map.Depth);
            int first = cells[HashCoord(target.Start)];
            var resident = slots[first];
            if (first != 0 && math.all(origin >= resident.Coordinate & end <= resident.Coordinate + (1 << resident.Depth))) {
                // A published ancestor is the only logical overlap.
                target.Outgoing.Add(first, 0);
                return;
            }

            // Clipping can hide every registered bucket of an overlapping map from this write.
            for (int slot = 1; slot <= capacity; slot++) {
                resident = slots[slot];
                if (resident.Coverage != 0 && math.all(origin < resident.Coordinate + (1 << resident.Depth) &
                    end > resident.Coordinate)) target.Outgoing.Add(slot, 0);
            }
        }

        private static PublicationGroup LinkTarget(Target target, bool supersede) {
            PublicationGroup group = null;
            foreach (int slot in target.Outgoing.Keys) {
                var waiting = slots[slot].Replacement;
                if (waiting == null) continue;
                if (supersede && waiting.Targets.RemoveAll(old => WithdrawIfOverlapping(old, target.Map)) != 0) {
                    RebuildGroup(waiting);
                    waiting = slots[slot].Replacement;
                }
                group ??= waiting;
            }

            group ??= new PublicationGroup();
            AddToGroup(group, target);
            return group;
        }

        private static bool WithdrawIfOverlapping(Target target, Map replacement) {
            var map = target.Map;
            if (math.any(map.CCoord >= replacement.CCoord + (1 << replacement.Depth) |
                replacement.CCoord >= map.CCoord + (1 << map.Depth))) return false;

            map.Pending = null;
            RetireStaging(map);
            return true;
        }

        private static void AddToGroup(PublicationGroup group, Target target) {
            target.Map.Pending = target;
            target.Group = group;
            group.Targets.Add(target);
            foreach (var hit in target.Outgoing) {
                group.Outgoing.TryGetValue(hit.Key, out int count);
                group.Outgoing[hit.Key] = count + hit.Value;
                slots[hit.Key].Replacement = group;
            }
        }

        private static void QueueIfComplete(PublicationGroup group) {
            group.Version++;
            foreach (var outgoing in group.Outgoing)
                if (outgoing.Value != slots[outgoing.Key].Coverage) return;

            readyGroups.Enqueue((group, group.Version), group.Targets.Count - group.Outgoing.Count);
        }

        private static void UnlinkGroup(PublicationGroup group) {
            group.Version++;
            foreach (int slot in group.Outgoing.Keys) slots[slot].Replacement = null;
            foreach (var target in group.Targets) target.Map.Pending = null;
        }

        private static void RemoveTarget(Target removed) {
            if (removed != null) RebuildGroup(removed.Group, removed);
        }

        private static void RebuildGroup(PublicationGroup group, Target removed = null) {
            UnlinkGroup(group);
            var changed = new HashSet<PublicationGroup>();
            foreach (var target in group.Targets)
                if (target != removed && TrackTarget(target.Map) is PublicationGroup replacement) changed.Add(replacement);
            foreach (var replacement in changed)
                if (replacement.Targets.Count != 0) QueueIfComplete(replacement);
            group.Targets.Clear();
            group.Outgoing.Clear();
        }

        private static void CountCoverage(int3 start, int3 end, Dictionary<int, int> counts) {
            Visit(start, end, coordinate => {
                int slot = cells[HashCoord(coordinate)];
                if (slot == 0) return;
                counts.TryGetValue(slot, out int hits);
                counts[slot] = hits + 1;
            });
        }

        private static void Publish(PublicationGroup group, int wrappedVictim, List<StagedMap> readers) {
            // Upload into free slots before replacing any lookup entries.
            foreach (var target in group.Targets) {
                var map = target.Map;
                if (!TryGetInput(map, out var input)) throw new InvalidOperationException("Missing staged map.");
                int slot = map.Slot = freeSlots.Pop();
                Upload(input, slot);
                LightBaker.RegisterChunk(map.CCoord, mapChunkSize, (uint)slot, 1 << map.Depth);
            }

            var displaced = new HashSet<int>();
            foreach (var target in group.Targets) {
                var map = target.Map;
                int slot = map.Slot;
                slots[slot].Owner = map;
                slots[slot].Coordinate = map.CCoord;
                slots[slot].Depth = map.Depth;
                slots[slot].Start = target.Start;
                slots[slot].End = target.End;
                ReplaceAddress(target, slot);
                Visit(target.Start, target.End, coordinate => {
                    int index = HashCoord(coordinate);
                    int previous = cells[index];
                    if (previous != 0) {
                        slots[previous].Coverage--;
                        displaced.Add(previous);
                    }
                    cells[index] = slot;
                });
                int3 size = target.End - target.Start;
                slots[slot].Coverage = size.x * size.y * size.z;
                RetireStaging(map, readers);
            }
            if (wrappedVictim != 0) {
                // The new lookup entries are already in place. Clear the old slot's remaining buckets.
                displaced.Remove(wrappedVictim);
                DiscardSlot(wrappedVictim);
            }
            foreach (int slot in displaced) {
                // A wrapped write can change the coverage a different group was waiting on.
                if (slots[slot].Replacement is PublicationGroup waiting) RebuildGroup(waiting);
                if (slots[slot].Coverage == 0 && (group.Outgoing.ContainsKey(slot) || !KeepResident(slot))) RetireSlot(slot);
            }
        }

        private static bool TryFit(PublicationGroup group, int growth, out int wrappedVictim) {
            wrappedVictim = 0;
            // A merge uploads one map. A split needs its net growth plus the spare.
            int shortage = math.max(1, growth + 1) - freeSlots.Count;
            if (shortage <= 0) return true;

            // A lone addition can publish into the spare and reclaim a departed slot it hits.
            if (freeSlots.Count == 1 && group.Targets.Count == 1) {
                var target = group.Targets[0];
                var hits = new Dictionary<int, int>();
                CountCoverage(target.Start, target.End, hits);
                foreach (int slot in hits.Keys) {
                    if (!CanReclaimSlot(slot)) continue;
                    wrappedVictim = slot;
                    return true;
                }
            }

            // A write into vacant buckets may still need space held by unrelated departed maps.
            var victims = new List<int>();
            for (int slot = 1; slot <= capacity && victims.Count < shortage; slot++) {
                var resident = slots[slot];
                if ((resident.Coverage != 0 || resident.Owner != null) && resident.Replacement != group &&
                    CanReclaimSlot(slot))
                    victims.Add(slot);
            }
            if (victims.Count < shortage) return false;
            foreach (int slot in victims) DiscardSlot(slot);
            return true;
        }

        private static bool CanReclaimSlot(int slot) => !KeepResident(slot) && !HasVisibleRegistration(slot);

        private static bool KeepResident(int slot) {
            var owner = slots[slot].Owner;
            return owner != null && IsChunkRegisterable(owner.CCoord, owner.Depth);
        }

        private static bool HasVisibleRegistration(int slot) {
            if (slots[slot].Coverage == 0) return false;
            var (start, end) = (slots[slot].Start, slots[slot].End);
            int3 min = OctreeTerrain.ViewPosCS - numChunksRadius;
            int3 visibleStart = math.max(start, min);
            int3 visibleEnd = math.min(end, min + windowAxis);
            if (math.any(visibleStart >= visibleEnd)) return false;
            if (start.Equals(visibleStart) && end.Equals(visibleEnd)) return true;
            for (int x = visibleStart.x; x < visibleEnd.x; x++)
                for (int y = visibleStart.y; y < visibleEnd.y; y++)
                    for (int z = visibleStart.z; z < visibleEnd.z; z++)
                        if (cells[HashCoord(new int3(x, y, z))] == slot) return true;
            return false;
        }

        private static void ReclaimStagingOnDemand() {
            if (retiredStaging.Count != 0) return;
            foreach (var map in maps.Values) {
                if (map.Staging == null || !map.MeshCollected || IsChunkRegisterable(map.CCoord, map.Depth)) continue;
                RemoveTarget(map.Pending);
                RetireStaging(map);
                return;
            }
        }

        private static void DiscardSlot(int slot) {
            if (slots[slot].Coverage != 0) {
                var (start, end) = (slots[slot].Start, slots[slot].End);
                DispatchLookup(replace.FindKernel("ClearSlotRegion"), slot, start, end);
                Visit(start, end, coordinate => {
                    int index = HashCoord(coordinate);
                    if (cells[index] == slot) cells[index] = 0;
                });
                slots[slot].Coverage = 0;
            }
            if (slots[slot].Replacement is PublicationGroup waiting) RebuildGroup(waiting);
            RetireSlot(slot);
        }

        private static bool DetachSlot(Map map) {
            int slot = map.Slot;
            if (slot == 0) return false;
            map.Slot = 0;
            slots[slot].Owner = null;
            if (slots[slot].Coverage != 0) return false;
            RetireSlot(slot);
            return true;
        }

        private static void RetireSlot(int slot) {
            // A later upload to this slot runs after the lookup switch on the same graphics queue.
            freeSlots.Push(slot);
            var owner = slots[slot].Owner;
            if (owner != null) owner.Slot = 0;
            slots[slot] = default;
        }

        private static void StoreStage(Map map, Input input, int count, MapData[] edits,
            GraphicsResourceContext commands) {
            // Queue allocation metadata and the initial payload write on the same context.
            uint address = commands.Memory.AllocateMemoryDirect(count, 1);
            if (!commands.Memory.GetDirectAllocation(address, 1, out var destination,
                out _, out _, out int offset, out int words) || words < count) {
                if (address != 0) commands.Memory.ReleaseMemory(address);
                throw new InvalidOperationException("Could not retain the terrain map.");
            }

            if (!commands.Work.CopyBuffer(input.Buffer, destination, input.Offset, offset, count, graphicsContext: commands)) {
                commands.Memory.ReleaseMemory(address);
                throw new InvalidOperationException("Could not copy the terrain map.");
            }
            if (edits != null) ApplyEdits(commands, destination, offset, input.Padded, edits);

            RetireStaging(map);
            var staging = new StagedMap {
                Context = commands,
                Address = address,
                Input = new Input(destination, offset, input.Padded, input.Packed),
                Ready = commands.id == GraphicsRendering.id,
            };
            map.Staging = staging;
            stagingCount++;
            if (!staging.Ready) {
                var owner = retiredStaging;
                GraphicsRendering.PollGraphicsContext(commands, _ => {
                    if (!ReferenceEquals(owner, retiredStaging)) return;
                    staging.Ready = true;
                    if (owner.Contains(staging)) ReleaseStaging(staging);
                    else if (map.Staging == staging && IsChunkRegisterable(map.CCoord, map.Depth))
                        PublishPending(map);
                });
            }
        }

        private static void MarkStaged(Map map) {
            if (map.Slot != 0 || !map.Staging.Ready) RemoveTarget(map.Pending);
            DetachSlot(map);
            map.NeedsUpdate = false;
            map.MeshCollected = false;
            if (map.Staging.Ready && IsChunkRegisterable(map.CCoord, map.Depth))
                PublishPending(map);
        }

        private static void ApplyEdits(GraphicsResourceContext commands, ComputeBuffer destination, int offset,
            bool padded, MapData[] edits) {
            int kernel = applyEdits.FindKernel("TranscribeStaged");
            commands.SetBufferData(commands.Work.Transfer, edits);
            commands.SetBuffer(applyEdits, kernel, "chunkData", commands.Work.Transfer);
            commands.SetBuffer(applyEdits, kernel, "_StagedMap", destination);
            commands.SetInt(applyEdits, "_StagedOffset", offset);
            commands.SetInt(applyEdits, "bSTART_map", 0);
            commands.SetInt(applyEdits, "numPointsPerAxis", mapChunkSize);
            commands.SetInt(applyEdits, "_StagedBorder", padded ? 1 : 0);
            DispatchMap(commands, applyEdits, kernel, mapChunkSize, mapChunkSize, mapChunkSize);
        }

        private static void RetireStaging(Map map, List<StagedMap> readers = null) {
            var staging = map.Staging;
            if (staging == null) return;
            map.Staging = null;
            retiredStaging.Add(staging);
            // An unfinished source can only have work on its producer context.
            if (!staging.Ready) return;
            if (readers != null) readers.Add(staging);
            else ReleaseAfterRendering(new[] { staging }, retiredStaging);
        }

        private static void ReleaseAfterRendering(IReadOnlyList<StagedMap> readers, HashSet<StagedMap> owner) {
            if (GraphicsGeneration.id != GraphicsRendering.id) {
                GraphicsGeneration.PollGraphicsContext(GraphicsRendering, _ => ReleaseCompleted());
            } else {
                // The shared queue uses readback completion as its marker.
                GraphicsRendering.RequestAsyncReadback(Storage.DirectAddresses, sizeof(uint), 0, request => {
                    if (!ReferenceEquals(retiredStaging, owner)) return;
                    if (request.hasError) ReleaseAfterRendering(readers, owner);
                    else ReleaseCompleted();
                });
            }

            void ReleaseCompleted() {
                if (!ReferenceEquals(retiredStaging, owner)) return;
                foreach (var staging in readers) ReleaseStaging(staging);
            }
        }

        private static void ReleaseStaging(StagedMap staging) {
            if (!retiredStaging.Remove(staging)) return;
            staging.Context.Memory.ReleaseMemory(staging.Address);
            stagingCount--;
        }

        private static void Upload(Input input, int slot) {
            var commands = GraphicsRendering;
            var destination = Storage.GetBuffer(slot, out int offset);
            if (input.Packed) {
                commands.Work.CopyBuffer(input.Buffer, destination, input.Offset, offset, mapWords, graphicsContext: commands);
                return;
            }
            int kernel = transcribe.FindKernel("TranscribeMap");
            BindUpload(commands, kernel, input, slot, destination);
            commands.SetInt(transcribe, ShaderIDProps.SizeWriteAxis, mapChunkSize);
            commands.SetInt(transcribe, ShaderIDProps.Offset, input.Padded ? 1 : 0);
            DispatchMap(commands, transcribe, kernel, mapChunkSize, mapChunkSize, mapChunkSize);
            if (!input.Padded) return;

            kernel = transcribe.FindKernel("TranscribeFaces");
            BindUpload(commands, kernel, input, slot, destination);
            commands.SetInt(transcribe, ShaderIDProps.SizeWriteAxis, mapChunkSize + 3);
            commands.SetInt(transcribe, ShaderIDProps.Offset, points);
            DispatchMap(commands, transcribe, kernel, mapChunkSize + 3, mapChunkSize + 3, 9);
        }

        private static void BindUpload(GraphicsResourceContext commands, int kernel, Input input, int slot, ComputeBuffer destination) {
            commands.SetBuffer(transcribe, kernel, ShaderIDProps.MemoryBuffer, destination);
            commands.SetBuffer(transcribe, kernel, ShaderIDProps.AddressDict, Storage.DirectAddresses);
            commands.SetBuffer(transcribe, kernel, ShaderIDProps.ChunkData, input.Buffer);
            commands.SetInt(transcribe, ShaderIDProps.AddressIndex, slot);
            commands.SetInt(transcribe, ShaderIDProps.StartRead, input.Offset);
            commands.SetInt(transcribe, ShaderIDProps.SizeReadAxis, input.Padded ? mapChunkSize + 3 : mapChunkSize);
        }

        private static void ReplaceAddress(Target target, int slot) {
            int stride = 1 << target.Map.Depth;
            int step = mapChunkSize / stride;
            int3 offset = (target.Start - target.Map.CCoord) * step;
            int packed = ((offset.x & 0xff) << 24) | ((offset.y & 0xff) << 16) | ((offset.z & 0xff) << 8) | (stride & 0xff);
            GraphicsRendering.SetInt(replace, ShaderIDProps.ChunkIncrement, step);
            GraphicsRendering.SetInt(replace, ShaderIDProps.StartOffset, packed);
            DispatchLookup(replace.FindKernel("CSMain"), slot, target.Start, target.End);
        }

        private static void DispatchLookup(int kernel, int slot, int3 start, int3 end) {
            var commands = GraphicsRendering;
            commands.SetBuffer(replace, kernel, ShaderIDProps.ChunkAddressDict, Address);
            commands.SetBuffer(replace, kernel, ShaderIDProps.AddressDict, Storage.DirectAddresses);
            commands.SetInt(replace, ShaderIDProps.AddressIndex, slot);
            commands.SetInts(replace, ShaderIDProps.OriginCCoord, new[] { start.x, start.y, start.z });
            int3 size = end - start;
            commands.SetInts(replace, ShaderIDProps.Dimension, new[] { size.x, size.y, size.z });
            DispatchMap(commands, replace, kernel, size.x, size.y, size.z);
        }

        private static void DispatchMap(GraphicsResourceContext commands, ComputeShader shader, int kernel, int x, int y, int z) {
            shader.GetKernelThreadGroupSizes(kernel, out uint width, out uint height, out uint depth);
            commands.Dispatch(shader, kernel, (x + (int)width - 1) / (int)width, (y + (int)height - 1) / (int)height,
                (z + (int)depth - 1) / (int)depth);
        }

        private static void GetCoverage(int3 origin, int depth, out int3 start, out int3 end) {
            int3 min = OctreeTerrain.ViewPosCS - numChunksRadius;
            start = math.max(origin, min);
            end = math.min(origin + (1 << depth), min + windowAxis);
        }

        private static void Visit(int3 start, int3 end, Action<int3> visit) {
            for (int x = start.x; x < end.x; x++)
                for (int y = start.y; y < end.y; y++)
                    for (int z = start.z; z < end.z; z++) visit(new int3(x, y, z));
        }
    }
}
