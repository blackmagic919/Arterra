using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Arterra.Configuration;
using Arterra.Data.Entity;
using Arterra.Core;
using Arterra.Core.Storage;
using Arterra.Engine.Terrain.Readback;
using Arterra.Utils;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Engine.Terrain
{
    /// <summary>
    /// Generates and retains a default chunk map without a TerrainChunk or GameObject.
    /// Build, RunAll, readback requests, and Release must run on the Unity main thread.
    /// Requires initialized generation resources and the runtime's command-buffer pump.
    /// Save data, entities, and registration in world map caches remain caller responsibilities.
    /// </summary>
    public class MapGenerationPipeline {
        private static readonly LinkedList<MapGenerationPipeline> instances = new();
        public static int Count => instances.Count;

        public readonly Map.Creator MapCreator;
        public readonly Structure.Creator StructCreator;
        public readonly Surface.Creator SurfCreator;
        public readonly AsyncGenInfoReadback MetaReadback;
        public readonly EntityGenerator Entities;
        public readonly int3 Origin;
        public readonly int Depth;
        public readonly bool IncludeBorder;

        private readonly Configuration.Quality.Terrain settings;
        private readonly TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private HashSet<TaskCompletionSource<MapData[]>> readbacks;
        private LinkedListNode<MapGenerationPipeline> registration;
        private uint mapAddress;
        private bool generateMap;
        private readonly bool regional;
        private int3 outputOffset;
        private GenerationRegion region;
        private int nativeReadbacks;

        public enum Stage {
            Idle, Pending, Surface, Structures, Map, Ready, Released
        }
        public Stage CurrentStage { get; private set; }
        public bool Active => CurrentStage != Stage.Released;
        public bool HasRetainedMap => mapAddress != 0;
        public bool IsReady => CurrentStage == Stage.Ready;
        public int3 CCoord => ChunkCoordinate(Origin, settings.mapChunkSize);
        public int SampleSize { get; }
        public int PointCount => checked(SampleSize * SampleSize * SampleSize);
        public int MapSkipInc => 1 << Depth;
        public int3 SampleOrigin => IncludeBorder ? Origin - MapSkipInc : Origin;

        /// <summary>
        /// Completes when generation and retention commands are recorded, not when the GPU
        /// finishes them. Use ReadbackAsync to await CPU data; CopyTo orders a GPU copy.
        /// Faults on generation failure and is canceled if released before generation finishes.
        /// </summary>
        public Task Completion => completion.Task;

        private MapGenerationPipeline(int3 origin, int depth, bool includeBorder, int mapChunkSize, bool regional) {
            settings = Config.CURRENT.Quality.Terrain.value;
            Origin = origin;
            Depth = depth;
            IncludeBorder = includeBorder;
            SampleSize = checked(mapChunkSize + (includeBorder ? BorderSamples : 0));
            this.regional = regional;

            MapCreator = new Map.Creator();
            StructCreator = new Structure.Creator();
            SurfCreator = new Surface.Creator();
            MetaReadback = new AsyncGenInfoReadback(StructCreator);
            Entities = new EntityGenerator();
        }

        // Matches the visual chunk layout: one sample before the origin and two after.
        private const int BorderSamples = 3;
        private const int MapStride = 1;
        private const int MapBytes = sizeof(uint);
        private const int MaxDepth = 30;

        /// <summary>
        /// Creates a pipeline for a cubic region in grid space. A size of zero uses the
        /// configured real-chunk size. Depth controls sample spacing.
        /// Alternate sizes and off-chunk origins produce map data using the world planning tiles.
        /// Regional origins must lie on the sample lattice at their requested depth.
        /// The caller owns the pipeline until Release.
        /// </summary>
        public static MapGenerationPipeline Build(int3 origin, int depth = 0, bool includeBorder = false,
            int mapChunkSize = 0) {
            if (depth < 0 || depth > MaxDepth)
                throw new ArgumentOutOfRangeException(nameof(depth));
            if (mapChunkSize < 0)
                throw new ArgumentOutOfRangeException(nameof(mapChunkSize));

            int canonicalSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            if (canonicalSize <= 0)
                throw new InvalidOperationException("The configured terrain chunk size must be positive.");

            int size = mapChunkSize == 0 ? canonicalSize : mapChunkSize;
            bool regional = size != canonicalSize || math.any(origin % canonicalSize != 0);
            int paddedSize = checked(size + (includeBorder ? BorderSamples : 0));
            int points = checked(paddedSize * paddedSize * paddedSize);
            _ = checked(points * MapBytes);

            if (regional) {
                int skip = 1 << depth;
                if (math.any(origin % skip != 0))
                    throw new ArgumentException("Regional origin must lie on the sample lattice.", nameof(origin));
                ValidateRegionAxis(origin.x, paddedSize, skip, canonicalSize, includeBorder);
                ValidateRegionAxis(origin.y, paddedSize, skip, canonicalSize, includeBorder);
                ValidateRegionAxis(origin.z, paddedSize, skip, canonicalSize, includeBorder);
            }

            var pipeline = new MapGenerationPipeline(origin, depth, includeBorder, size, regional);
            pipeline.registration = instances.AddLast(pipeline);
            return pipeline;
        }

        private static void ValidateRegionAxis(int origin, int size, int skip, int canonicalSize, bool includeBorder) {
            int first = checked(origin - (includeBorder ? skip : 0));
            _ = checked((int)(first + (long)(size - 1) * skip));
            int firstTile = ChunkCoordinate(new int3(first / skip), canonicalSize).x;
            _ = checked(firstTile * canonicalSize * skip);
        }

        private static int3 ChunkCoordinate(int3 position, int axisSize) {
            int3 quotient = position / axisSize;
            return quotient - math.select(new int3(0), new int3(1), position % axisSize < 0);
        }

        /// <summary>Requests generation once. Repeated calls do not restart the pipeline.</summary>
        public Task Start(bool generateMap = true) {
            if (CurrentStage == Stage.Idle) {
                if (regional && !generateMap)
                    throw new InvalidOperationException("A regional pipeline requires map generation.");
                this.generateMap = generateMap;
                CurrentStage = Stage.Pending;
            }
            return completion.Task;
        }

        /// <summary>Call from the runtime generation loop before processing its event queue.</summary>
        public static void RunAll() {
            var current = instances.First;
            while (current != null) {
                var next = current.Next;
                current.Value.Update();
                current = next;
            }
        }

        /// <summary>Queues the next region through the shared generation stages.</summary>
        public void Update() {
            if (CurrentStage != Stage.Pending) return;
            Register(Stage.Surface, priorities.planning);
            Register(Stage.Structures, priorities.structure);
            Register(Stage.Map, priorities.generation);
            CurrentStage = Stage.Surface;
        }

        private void Register(Stage stage, priorities priority) {
            ArterraRuntime.Register(new ArterraRuntime.EventTask {
                task = RunStage,
                id = (int)priority,
                cancelToken = () => !Active,
                processToken = () => CurrentStage == stage,
            });
        }

        private void RunStage() {
            if (!Active) return;
            try {
                switch (CurrentStage) {
                    case Stage.Surface:
                        region = GetGenerationRegion();
                        SurfCreator.SampleSurfaceMaps(region.SampleOrigin.xz, region.SampleSize, MapSkipInc);
                        CurrentStage = Stage.Structures;
                        break;
                    case Stage.Structures:
                        if (Depth <= settings.MaxStructureDepth) {
                            int3 lastSample = region.SampleOrigin + (region.Size - 1) * MapSkipInc;
                            StructCreator.PlanStructuresGPU(MetaReadback, region.PlanOrigin,
                                settings.mapChunkSize, settings.IsoLevel, Depth,
                                regional ? region.SampleOrigin : (int3?)null, regional ? lastSample : (int3?)null);
                        }
                        CurrentStage = Stage.Map;
                        break;
                    case Stage.Map:
                        if (generateMap) GenerateMap();
                        if (regional) {
                            MetaReadback.Release();
                            StructCreator.ReleaseStructure();
                            SurfCreator.ReleaseMap();
                            if (AdvanceRegion()) {
                                CurrentStage = Stage.Pending;
                                break;
                            }
                        }
                        CurrentStage = Stage.Ready;
                        completion.TrySetResult(true);
                        break;
                }
            } catch (Exception exception) {
                completion.TrySetException(exception);
                Release();
            }
        }

        private void GenerateMap() {
            var context = GraphicsGeneration;
            if (mapAddress == 0) {
                mapAddress = context.Memory.AllocateMemoryDirect(PointCount, MapStride);
                if (mapAddress == 0)
                    throw new InvalidOperationException("Could not allocate the generated map.");
            }
            if (!context.Memory.GetDirectAllocation(mapAddress, MapStride, out ComputeBuffer destination,
                out _, out _, out int destinationStart, out int count) || count < PointCount)
                throw new InvalidOperationException("The generated map allocation is unavailable.");

            MapCreator.GenerateBaseChunk(region.SampleOrigin, SurfCreator.SurfaceMapAddress,
                region.SampleSize, MapSkipInc, settings.IsoLevel);
            if (Depth <= settings.MaxStructureDepth) {
                int writeSize = settings.mapChunkSize + region.WriteBorder;
                StructCreator.GenerateStrucutresGPU(writeSize, MapSkipInc, Map.Creator.bufferOffsets.rawMapStart,
                    settings.IsoLevel, region.PlanOrigin, region.SampleSize, region.WriteBorder,
                    clipStart: region.ClipStart, clipEnd: math.min(new int3(writeSize), region.ClipStart + region.Size));
            }

            MapCreator.PackRegion(destination, destinationStart, SampleSize, outputOffset, region.SampleSize, region.Size);
        }

        private readonly struct GenerationRegion {
            public readonly int3 SampleOrigin;
            public readonly int3 PlanOrigin;
            public readonly int3 Size;
            public readonly int3 ClipStart;
            public readonly int WriteBorder;
            public int SampleSize => math.cmax(Size);

            public GenerationRegion(int3 sampleOrigin, int3 planOrigin, int3 size, int3 clipStart, int writeBorder = 0) {
                SampleOrigin = sampleOrigin;
                PlanOrigin = planOrigin;
                Size = size;
                ClipStart = clipStart;
                WriteBorder = writeBorder;
            }
        }

        // Ordinary chunk callers retain their surface and metadata. Map-only requests can
        // cover multiple planning tiles and emit each tile's owned samples into one map.
        private GenerationRegion GetGenerationRegion() {
            if (!regional)
                return new GenerationRegion(SampleOrigin, Origin, new int3(SampleSize), new int3(0), IncludeBorder ? 1 : 0);

            int tileSize = settings.mapChunkSize;
            int skip = MapSkipInc;
            int3 firstSample = SampleOrigin / skip + outputOffset;
            int3 tileStart = ChunkCoordinate(firstSample, tileSize) * tileSize;
            int3 offsetInTile = firstSample - tileStart;
            int3 size = math.min(tileSize - offsetInTile, SampleSize - outputOffset);
            return new GenerationRegion(firstSample * skip, tileStart * skip, size, offsetInTile);
        }

        private bool AdvanceRegion() {
            outputOffset.z += region.Size.z;
            if (outputOffset.z < SampleSize) return true;
            outputOffset.z = 0;
            outputOffset.y += region.Size.y;
            if (outputOffset.y < SampleSize) return true;
            outputOffset.y = 0;
            outputOffset.x += region.Size.x;
            return outputOffset.x < SampleSize;
        }

        /// <summary>
        /// Records a copy on the generation context. The destination must hold packed uint
        /// MapData entries and remain alive until the GPU has consumed the command.
        /// Cross-context synchronization remains the consumer's responsibility.
        /// </summary>
        public void CopyTo(ComputeBuffer destination, int destinationOffset = 0) {
            if (destination == null) throw new System.ArgumentNullException(nameof(destination));
            if (destination.stride != MapBytes || destinationOffset < 0 ||
                destinationOffset > destination.count - PointCount)
                throw new ArgumentException("Destination must have room for the packed map.", nameof(destination));
            GetMap(out ComputeBuffer source, out int sourceOffset);
            var context = GraphicsGeneration;
            if (!context.Work.CopyBuffer(source, destination, sourceOffset, destinationOffset,
                PointCount, graphicsContext: context))
                throw new InvalidOperationException("Could not copy the generated map.");
        }

        /// <summary>
        /// Waits for generation and copies the map to caller-owned native memory.
        /// Keep the destination allocated and exclusively available until the task completes.
        /// An issued readback cannot be canceled: Release reports cancellation only after it
        /// finishes writing. Await this task before disposing the destination or shutting down graphics.
        /// Offsets are in MapData entries, not bytes. Border samples are included if requested.
        /// </summary>
        public async Task ReadbackAsync(NativeArray<MapData> destination, int destinationOffset = 0) {
            if (!destination.IsCreated || destinationOffset < 0 ||
                destinationOffset > destination.Length - PointCount)
                throw new ArgumentException("Destination must have room for the generated map.", nameof(destination));

            await Completion;
            if (!Active) throw new OperationCanceledException();
            GetMap(out ComputeBuffer source, out int sourceOffset);
            var output = destination.GetSubArray(destinationOffset, PointCount);
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Do not add this task to readbacks: Release must not signal that the caller's
            // native memory is available while an issued GPU write is still outstanding.
            nativeReadbacks++;
            try {
                GraphicsGeneration.RequestAsyncReadbackIntoNativeArray(ref output, source,
                    checked(PointCount * MapBytes), checked(sourceOffset * MapBytes), request => {
                        if (!Active) pending.TrySetCanceled();
                        else if (request.hasError)
                            pending.TrySetException(new InvalidOperationException("GPU map readback failed."));
                        else pending.TrySetResult(true);
                    });
                await pending.Task;
            } finally { nativeReadbacks--; }
        }

        /// <summary>Reads the generated map into a new managed array.</summary>
        public async Task<MapData[]> ReadbackAsync() {
            await Completion;
            if (!Active) throw new OperationCanceledException();
            GetMap(out ComputeBuffer source, out int sourceOffset);
            var pending = new TaskCompletionSource<MapData[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            (readbacks ??= new()).Add(pending);
            try {
                // The context snapshots the map before its allocation can be reused.
                GraphicsGeneration.RequestAsyncReadback(source, checked(PointCount * MapBytes),
                    checked(sourceOffset * MapBytes), request => {
                        if (!Active) return;
                        try {
                            if (request.hasError)
                                throw new InvalidOperationException("GPU map readback failed.");
                            pending.TrySetResult(request.GetData<MapData>().ToArray());
                        } catch (Exception exception) {
                            pending.TrySetException(exception);
                        }
                    });
                return await pending.Task;
            } finally {
                readbacks.Remove(pending);
            }
        }

        /// <summary>Current retained buffer and offset in packed map entries. Consume on the generation context.</summary>
        public void GetMap(out ComputeBuffer source, out int offset) {
            if (!Active) throw new ObjectDisposedException(nameof(MapGenerationPipeline));
            if (!IsReady) throw new InvalidOperationException("Await Completion before accessing the GPU map.");
            if (!GraphicsGeneration.Memory.GetDirectAllocation(mapAddress, MapStride, out source,
                out _, out _, out offset, out int count) || count < PointCount)
                throw new InvalidOperationException("The generated map allocation is unavailable.");
        }

        /// <summary>Release only the retained GPU map after its readbacks and publication copy are recorded/completed.</summary>
        public void ReleaseMap() {
            if (nativeReadbacks != 0 || (readbacks != null && readbacks.Count != 0))
                throw new InvalidOperationException("Finish map readbacks before releasing retained storage.");
            if (mapAddress != 0) GraphicsGeneration.Memory.ReleaseMemory(mapAddress);
            mapAddress = 0;
        }

        public void Cancel() => Release();

        /// <summary>
        /// Cancels queued work and managed readbacks, and frees owned allocations.
        /// Native readback tasks remain pending until their GPU writes finish. Recorded GPU commands
        /// are not retracted; releases are ordered through the generation memory manager.
        /// Call before generation resources are shut down. Safe to call more than once.
        /// </summary>
        public void Release() {
            if (!Active) return;
            CurrentStage = Stage.Released;
            instances.Remove(registration);
            registration = null;
            completion.TrySetCanceled();
            if (readbacks != null) {
                foreach (var pending in readbacks) pending.TrySetCanceled();
                readbacks.Clear();
            }

            Entities.Release(CCoord);
            MetaReadback.Release();
            StructCreator.ReleaseStructure();
            SurfCreator.ReleaseMap();
            if (mapAddress != 0) GraphicsGeneration.Memory.ReleaseMemory(mapAddress);
            mapAddress = 0;
        }

        /// <summary>Release outstanding requests before shutting down the generation context.</summary>
        public static void ReleaseAll() {
            while (instances.First != null) instances.First.Value.Release();
        }
    }
}
