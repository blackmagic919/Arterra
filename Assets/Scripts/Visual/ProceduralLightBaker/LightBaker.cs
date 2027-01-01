using System;
using Unity.Mathematics;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Engine.Terrain;
using Arterra.Utils;
using Arterra.Core;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Configuration.Quality
{
    /// <summary>
    /// Settings for the light baker, responsible for dynamically baking
    /// lighting in the world as the world changes. Light-baking is based off
    /// a procedurally rebaking system that propogates light divided into sub-chunks
    /// within a terrain chunk of the world.
    /// </summary>
    [Serializable]
    public struct LightBaker
    {
        /// <summary>
        /// The size of lighting sub-chunks relative to the size of the chunk.
        /// = <see cref="Arterra.Configuration.Quality.Terrain.mapChunkSize"/> / SubChunkSize
        /// </summary>
        public int SubChunkDivisions;
        /// <summary> The maximum number of object light
        /// sub-chunks that can be updated in a single tick.
        /// Constrains both time and memory usage of the light baker.
        /// Recommended less than 2k </summary>
        public int MaxObjectSubChunkUpdatesPerTick;
        /// <summary> The maximum number of shadow sub-chunks
        /// that can be updated in a single tick.
        /// Constrains both time and memory usage of the light baker.
        /// Recommended less than 15k </summary>
        public int MaxShadowSubChunkUpdatesPerTick;
    }
}

namespace Arterra.Engine.Rendering
{
    public static class LightBaker
    {
        private static ComputeShader ChunkLightPrimer;
        private static ComputeShader LightSetupPrimer;
        private static ComputeShader ObjectLightShader;
        private static ComputeShader ShadowShader;
        private static ComputeBuffer DirtyShadowSubChunks;
        private static ComputeBuffer DirtyObjectSubChunks;
        private static ComputeBuffer SubChunkUpdateBuffer;
        private static ComputeBuffer LightDirtyFlags;
        private static BakeQueueOffsets DirtyQueueOffsets;
        private static UpdateQueueOffsets TickUpdateOffsets;
        private static Arterra.Configuration.Quality.LightBaker Settings => Config.CURRENT.Quality.Lighting;

        static LightBaker()
        { //That's a lot of Compute Shaders XD
            ChunkLightPrimer = Resources.Load<ComputeShader>("Compute/LightBaker/ChunkLightPrimer");
            LightSetupPrimer = Resources.Load<ComputeShader>("Compute/LightBaker/SubchunkPrimer");
            ObjectLightShader = Resources.Load<ComputeShader>("Compute/LightBaker/ObjectLightBaker");
            ShadowShader = Resources.Load<ComputeShader>("Compute/LightBaker/ShadowBaker");
        }

        public static void Initialize()
        {
            GraphicsResourceContext gpuContext = GraphicsRendering;
            var storage = GPUMapManager.Storage;
            Arterra.Configuration.Quality.Terrain terrain = Config.CURRENT.Quality.Terrain;
            int maxLeaves = OctreeTerrain.BalancedOctree.GetMaxLeafCount(terrain.MaxDepth, terrain.Balance,
                terrain.MinChunkRadius, terrain.mapChunkSize);
            // Entries from the previous layout can still be queued while replacements are primed.
            int NumChunks = Math.Max(storage.SlotCount, checked(2 * maxLeaves));
            int SubChunkCount = Settings.SubChunkDivisions * Settings.SubChunkDivisions * Settings.SubChunkDivisions;
            int SubChunkSize = terrain.mapChunkSize / Settings.SubChunkDivisions;
            SubChunkCount = checked(SubChunkCount * NumChunks);

            DirtyShadowSubChunks = new ComputeBuffer(SubChunkCount + 1, sizeof(uint) * 2, ComputeBufferType.Structured);
            DirtyObjectSubChunks = new ComputeBuffer(SubChunkCount + 1, sizeof(uint) * 2, ComputeBufferType.Structured);
            DirtyQueueOffsets = new BakeQueueOffsets(0, SubChunkCount);
            TickUpdateOffsets = new UpdateQueueOffsets(0, Settings.MaxShadowSubChunkUpdatesPerTick, Settings.MaxObjectSubChunkUpdatesPerTick);
            SubChunkUpdateBuffer = new ComputeBuffer(TickUpdateOffsets.bufferEnd * 2, sizeof(uint), ComputeBufferType.Structured);
            gpuContext.SetBufferData(DirtyShadowSubChunks, new uint2[] { 0 }, 0, DirtyQueueOffsets.QueueCount, 1);
            gpuContext.SetBufferData(DirtyObjectSubChunks, new uint2[] { 0 }, 0, DirtyQueueOffsets.QueueCount, 1);

            int mapSize = terrain.mapChunkSize * terrain.mapChunkSize * terrain.mapChunkSize;
            int mapFullSize = GetLightMapStart();
            int lightMapSize = Mathf.CeilToInt(mapSize / 2.0f);
            int hashOffset = mapFullSize + lightMapSize;
            int hashWords = GetLightHashWords();
            if (storage.IsPaged) {
                // A bake can flag neighbors on any page for the next tick.
                LightDirtyFlags = new ComputeBuffer(checked(storage.SlotCount * hashWords), sizeof(uint),
                    ComputeBufferType.Structured) { name = "Terrain light dirty flags" };
            }
            int IsoValue = Mathf.RoundToInt(terrain.IsoLevel * 255.0f);
            SetGlobalLightSamplerData(IsoValue, mapFullSize);

            int kernel = LightSetupPrimer.FindKernel("PrimeSubchunks");
            BindLightStorage(gpuContext, LightSetupPrimer, kernel, hashOffset, hashWords);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "_ChunkAddressDict", GPUMapManager.Address);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "DirtyShadowSubChunks", DirtyShadowSubChunks);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "DirtyObjectSubChunks", DirtyObjectSubChunks);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "CurUpdateSubChunks", SubChunkUpdateBuffer);
            kernel = LightSetupPrimer.FindKernel("PrimeQueue");
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "DirtyShadowSubChunks", DirtyShadowSubChunks);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "DirtyObjectSubChunks", DirtyObjectSubChunks);
            gpuContext.SetBuffer(LightSetupPrimer, kernel, "CurUpdateSubChunks", SubChunkUpdateBuffer);

            gpuContext.SetInts(LightSetupPrimer, "bCOUNT", new int[] { DirtyQueueOffsets.QueueCount, TickUpdateOffsets.ShadowCount, TickUpdateOffsets.ObjectCount });
            gpuContext.SetInts(LightSetupPrimer, "bSTART", new int[] { DirtyQueueOffsets.QueueStart, TickUpdateOffsets.ShadowStart, TickUpdateOffsets.ObjectStart });
            gpuContext.SetInt(LightSetupPrimer, "ShadowUpdateCount", Settings.MaxShadowSubChunkUpdatesPerTick);
            gpuContext.SetInt(LightSetupPrimer, "ObjectUpdateCount", Settings.MaxObjectSubChunkUpdatesPerTick);
            gpuContext.SetInt(LightSetupPrimer, "QueueSize", SubChunkCount);

            kernel = ObjectLightShader.FindKernel("BakeLights");
            BindLightStorage(gpuContext, ObjectLightShader, kernel, hashOffset, hashWords);
            gpuContext.SetBuffer(ObjectLightShader, kernel, "_ChunkAddressDict", GPUMapManager.Address);
            gpuContext.SetBuffer(ObjectLightShader, kernel, "DirtySubChunks", DirtyObjectSubChunks);
            gpuContext.SetBuffer(ObjectLightShader, kernel, "CurUpdateSubChunks", SubChunkUpdateBuffer);
            gpuContext.SetInts(ObjectLightShader, "bCOUNT", new int[] { DirtyQueueOffsets.QueueCount, TickUpdateOffsets.ShadowCount, TickUpdateOffsets.ObjectCount });
            gpuContext.SetInts(ObjectLightShader, "bSTART", new int[] { DirtyQueueOffsets.QueueStart, TickUpdateOffsets.ShadowStart, TickUpdateOffsets.ObjectStart });
            gpuContext.SetInt(ObjectLightShader, "QueueSize", SubChunkCount);
            gpuContext.SetInt(ObjectLightShader, "chunkLMOffset", mapFullSize);
            gpuContext.SetInt(ObjectLightShader, "subChunkSize", SubChunkSize);
            gpuContext.SetInt(ObjectLightShader, "subChunksAxis", Settings.SubChunkDivisions);
            gpuContext.SetInt(ObjectLightShader, "IsoLevel", IsoValue);
            gpuContext.SetInt(ObjectLightShader, "mapChunkSize", terrain.mapChunkSize); //as int
            gpuContext.SetInt(ObjectLightShader, "numPointsPerAxis", terrain.mapChunkSize); //as uint

            kernel = ShadowShader.FindKernel("BakeLights");
            BindLightStorage(gpuContext, ShadowShader, kernel, hashOffset, hashWords);
            gpuContext.SetBuffer(ShadowShader, kernel, "_ChunkAddressDict", GPUMapManager.Address);
            gpuContext.SetBuffer(ShadowShader, kernel, "DirtySubChunks", DirtyShadowSubChunks);
            gpuContext.SetBuffer(ShadowShader, kernel, "CurUpdateSubChunks", SubChunkUpdateBuffer);
            gpuContext.SetInts(ShadowShader, "bCOUNT", new int[] { DirtyQueueOffsets.QueueCount, TickUpdateOffsets.ShadowCount, TickUpdateOffsets.ObjectCount });
            gpuContext.SetInts(ShadowShader, "bSTART", new int[] { DirtyQueueOffsets.QueueStart, TickUpdateOffsets.ShadowStart, TickUpdateOffsets.ObjectStart });
            gpuContext.SetInt(ShadowShader, "QueueSize", SubChunkCount);
            gpuContext.SetInt(ShadowShader, "chunkLMOffset", mapFullSize);
            gpuContext.SetInt(ShadowShader, "subChunkSize", SubChunkSize);
            gpuContext.SetInt(ShadowShader, "subChunksAxis", Settings.SubChunkDivisions);
            gpuContext.SetInt(ShadowShader, "IsoLevel", IsoValue);
            gpuContext.SetInt(ShadowShader, "mapChunkSize", terrain.mapChunkSize); //as int
            gpuContext.SetInt(ShadowShader, "numPointsPerAxis", terrain.mapChunkSize); //as uint

            kernel = ChunkLightPrimer.FindKernel("CopyHash");
            BindLightStorage(gpuContext, ChunkLightPrimer, kernel, hashOffset, hashWords);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, "_ChunkAddressDict", GPUMapManager.Address);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, ShaderIDProps.AddressDict, storage.DirectAddresses);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, "DirtySubChunks", DirtyObjectSubChunks); //Object Light is DirtySubChunks
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, "DirtyShadowSubChunks", DirtyShadowSubChunks);
            kernel = ChunkLightPrimer.FindKernel("CleanChunk");
            BindLightStorage(gpuContext, ChunkLightPrimer, kernel, hashOffset, hashWords);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, "_ChunkAddressDict", GPUMapManager.Address);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, ShaderIDProps.AddressDict, storage.DirectAddresses);
            gpuContext.SetBuffer(ChunkLightPrimer, kernel, "DirtySubChunks", DirtyObjectSubChunks);

            gpuContext.SetInts(ChunkLightPrimer, "bCOUNT", new int[] { DirtyQueueOffsets.QueueCount, TickUpdateOffsets.ShadowCount, TickUpdateOffsets.ObjectCount });
            gpuContext.SetInts(ChunkLightPrimer, "bSTART", new int[] { DirtyQueueOffsets.QueueStart, TickUpdateOffsets.ShadowStart, TickUpdateOffsets.ObjectStart });
            gpuContext.SetInt(ChunkLightPrimer, "chunkLMOffset", mapFullSize);
            gpuContext.SetInt(ChunkLightPrimer, "subChunkSize", SubChunkSize);
            gpuContext.SetInt(ChunkLightPrimer, "subChunksAxis", Settings.SubChunkDivisions);
            gpuContext.SetInt(ChunkLightPrimer, "QueueSize", SubChunkCount);
            gpuContext.SetInt(ChunkLightPrimer, "numPointsPerAxis", terrain.mapChunkSize); //as uint
            gpuContext.SetInt(ChunkLightPrimer, "IsoLevel", IsoValue); //as int

            ArterraRuntime.MainLateUpdateTasks.Enqueue(new ArterraRuntime.IndirectUpdate(IterateLightUpdate));
        }

        public static void Release()
        {
            DirtyShadowSubChunks?.Dispose();
            DirtyObjectSubChunks?.Dispose();
            SubChunkUpdateBuffer?.Dispose();
            LightDirtyFlags?.Dispose();
            LightDirtyFlags = null;

            Shader.SetGlobalBuffer(ShaderIDProps.BakedLightChunkAddressDict, (ComputeBuffer)null);
            Shader.SetGlobalInteger(ShaderIDProps.BakedLightIsoLevel, 0);
            Shader.SetGlobalInteger(ShaderIDProps.BakedLightChunkLMOffset, 0);
        }

        public static int GetLightMapLength()
        {
            int mapChunkSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            int mapSize = mapChunkSize * mapChunkSize * mapChunkSize;
            return Mathf.CeilToInt(mapSize / 2.0f) + GetLightHashWords();
        }

        public static int GetLightMapStart()
        {
            int mapChunkSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            int mapSize = mapChunkSize * mapChunkSize * mapChunkSize;
            int mapFullSize = mapSize + (mapChunkSize + 3) * (mapChunkSize + 3) * 9;
            return mapFullSize;
        }

        private static void SetGlobalLightSamplerData(int isoValue, int lightMapOffset)
        {
            Shader.EnableKeyword("NO_EDITORLIGHTING");
            Shader.SetGlobalBuffer(ShaderIDProps.BakedLightChunkAddressDict, GPUMapManager.Address);
            Shader.SetGlobalInteger(ShaderIDProps.BakedLightIsoLevel, isoValue);
            Shader.SetGlobalInteger(ShaderIDProps.BakedLightChunkLMOffset, lightMapOffset);
        }

        public static void RegisterChunk(int3 CCoord, int mapChunkSize, uint slot, int wSkipInc)
        {
            GraphicsResourceContext gpuContext = GraphicsRendering;
            int hashWords = GetLightHashWords();
            gpuContext.SetInts(ChunkLightPrimer, "CCoord", new int[] { CCoord.x, CCoord.y, CCoord.z });
            gpuContext.SetInt(ChunkLightPrimer, "numLightUnits", hashWords);
            gpuContext.SetInt(ChunkLightPrimer, "nChunkAddress", (int)slot);
            gpuContext.SetInt(ChunkLightPrimer, "SkipInc", wSkipInc);

            int kernel = ChunkLightPrimer.FindKernel("CopyHash");
            ChunkLightPrimer.GetKernelThreadGroupSizes(kernel, out uint threadGroupSize, out _, out _);
            int numThreads = Mathf.CeilToInt(hashWords / (float)threadGroupSize);
            gpuContext.Dispatch(ChunkLightPrimer, kernel, numThreads, 1, 1);

            kernel = ChunkLightPrimer.FindKernel("CleanChunk");
            var storage = GPUMapManager.Storage;
            if (storage.IsPaged) storage.BindWritePage(gpuContext, ChunkLightPrimer, kernel,
                ShaderIDProps.MemoryBuffer, storage.PageOf((int)slot));
            ChunkLightPrimer.GetKernelThreadGroupSizes(kernel, out threadGroupSize, out _, out _);
            numThreads = Mathf.CeilToInt(mapChunkSize / (float)threadGroupSize);
            gpuContext.Dispatch(ChunkLightPrimer, kernel, numThreads, numThreads, (numThreads + 1) / 2);
        }

        public static void IterateLightUpdate(MonoBehaviour mono)
        {
            GraphicsResourceContext gpuContext = GraphicsRendering;
            int kernel = LightSetupPrimer.FindKernel("PrimeSubchunks");
            LightSetupPrimer.GetKernelThreadGroupSizes(kernel, out uint threadGroupSize, out _, out _);
            int maxUpdates = Math.Max(Settings.MaxShadowSubChunkUpdatesPerTick, Settings.MaxObjectSubChunkUpdatesPerTick);
            if (maxUpdates == 0) return;

            int numThreads = Mathf.CeilToInt(maxUpdates / (float)threadGroupSize);
            gpuContext.Dispatch(LightSetupPrimer, kernel, numThreads, 1, 1);

            kernel = LightSetupPrimer.FindKernel("PrimeQueue");
            gpuContext.Dispatch(LightSetupPrimer, kernel, 1, 1, 1);

            BakeLightUpdates(gpuContext, ShadowShader, TickUpdateOffsets.ShadowCount);
            BakeLightUpdates(gpuContext, ObjectLightShader, TickUpdateOffsets.ObjectCount * 2);

            //int2[] count = new int2[4];
            //DirtyObjectSubChunks.GetData(count, 0, 0, 4);
            //Debug.Log("Count: " + count[0].xy);
        }

        private static void BakeLightUpdates(GraphicsResourceContext context, ComputeShader shader, int countOffset)
        {
            int kernel = shader.FindKernel("BakeLights");
            var args = context.Args.CountToArgs(shader, SubChunkUpdateBuffer, countOffset, kernel);
            var storage = GPUMapManager.Storage;
            if (!storage.IsPaged) {
                context.DispatchIndirect(shader, kernel, args);
                return;
            }

            for (int page = 0; page < storage.PageCount; page++) {
                storage.BindWritePage(context, shader, kernel, ShaderIDProps.MemoryBuffer, page);
                context.DispatchIndirect(shader, kernel, args);
            }
        }

        private static void BindLightStorage(GraphicsResourceContext context, ComputeShader shader, int kernel,
            int hashOffset, int hashWords)
        {
            var storage = GPUMapManager.Storage;
            if (storage.IsPaged) {
                context.SetBuffer(shader, kernel, "_LightDirtyFlags", LightDirtyFlags);
                context.SetInt(shader, "_LightHashWords", hashWords);
            } else {
                storage.BindWritePage(context, shader, kernel, ShaderIDProps.MemoryBuffer, 0);
                context.SetInt(shader, "chunkLHOffset", hashOffset);
            }
        }

        private static int GetLightHashWords()
        {
            int axis = Settings.SubChunkDivisions;
            return (axis * axis * axis + 3) / 4;
        }

        public struct BakeQueueOffsets : BufferOffsets
        {
            /// <summary> The index of the element tracking the amount of items in the queue. </summary>
            public int QueueCount;
            /// <summary> The index of the element tracking the start of the queue. </summary>
            public int QueueStart;
            private int offsetStart; private int offsetEnd;
            /// <summary> The start of the buffer region that is used by the Map & Mesh generator.
            /// See <see cref="BufferOffsets.bufferStart"/> for more info. </summary>
            public int bufferStart { get { return offsetStart; } }
            /// <summary> The end of the buffer region that is used by the Map & Mesh generator.
            /// See <see cref="BufferOffsets.bufferEnd"/> for more info. </summary>
            public int bufferEnd { get { return offsetEnd; } }

            public BakeQueueOffsets(int start, int size)
            {
                offsetStart = start;
                QueueCount = start;
                QueueStart = QueueCount + 1;
                offsetEnd = QueueCount + size;
            }
        }

        public struct UpdateQueueOffsets : BufferOffsets
        {
            /// <summary> The index of the element tracking the amount of items in the queue. </summary>
            public int ShadowCount;
            /// <summary> The index of the element tracking the start of the queue. </summary>
            public int ShadowStart;
            /// <summary> The index of the element tracking the amount of object light subchunks in the queue. </summary>
            public int ObjectCount;
            /// <summary> The index of the element tracking the start of the object light subchunk queue. </summary>
            public int ObjectStart;
            private int offsetStart; private int offsetEnd;
            /// <summary> The start of the buffer region that is used by the Map & Mesh generator.
            /// See <see cref="BufferOffsets.bufferStart"/> for more info. </summary>
            public int bufferStart { get { return offsetStart; } }
            /// <summary> The end of the buffer region that is used by the Map & Mesh generator.
            /// See <see cref="BufferOffsets.bufferEnd"/> for more info. </summary>
            public int bufferEnd { get { return offsetEnd; } }

            public UpdateQueueOffsets(int start, int shadSize, int objSize)
            {
                offsetStart = start;
                ShadowCount = start;
                ShadowStart = ShadowCount + 1;
                ObjectCount = ShadowStart + shadSize;
                ObjectStart = ObjectCount + 1;
                offsetEnd = ObjectStart + objSize;
            }
        }
    }
}
