using Unity.Mathematics;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Engine.Terrain.Structure;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Core.Storage {
    /// <summary>CPU-owned wrapped lookups for GPU structure data. Replacing a key reaps its slot.</summary>
    internal static partial class GPUStructureManager {
        private const int RegularAxis = 32;
        private const int JigsawAxis = 24;
        private static GraphicsResourceContext storageContext;
        private static uint regularAddress, jigsawAddress;
        private static ComputeShader regularTranscriber;
        private static ComputeBuffer regularRequests;
        private static Entry[] regularLookup;
        private static RegularCacheRequest[] regularRequestData;
        private static int regularSlotCapacity, regularGridSize, maxLoD;
        private static int regularStructureCounter, regularStartCounter;
        private static int prepareRegularSlots, countRegularPlacements, buildRegularPrefixes;
        private static int writeRegularPlacements, readRegularPlacements;
        private static int regularRequestCount, regularIso;
        private static int3 regularFirstCell, regularSize;
        private static bool regularReads, regularWrites;
        internal static bool Initialized => storageContext != null;

        private struct Entry {
            public int3 Cell;
            public int Iso;
            public uint Levels;

            public readonly bool Matches(int3 cell, int iso) => Levels != 0 && Iso == iso && math.all(Cell == cell);
        }

        private struct RegularCacheRequest {
            public uint Slot;
            public uint LowestLoDPlusOne;
            public uint WriteFromLoDPlusOne;
            public uint RequestedLoDPlusOne;
        }

        private static int RegularHeaderSize => (maxLoD + 2 + Creator.STRUCTURE_STRIDE_WORD - 1) / Creator.STRUCTURE_STRIDE_WORD;

        internal static void Initialize() {
            Release();
            var generation = Config.CURRENT.Generation.Structures.value;
            regularGridSize = generation.EffectiveGridSize;
            maxLoD = generation.maxLoD;
            regularSlotCapacity = 0;
            for (int lod = 0; lod <= maxLoD; lod++) {
                int capacity = Mathf.CeilToInt(generation.StructureChecksPerChunk * Mathf.Pow(Mathf.Abs(generation.LoDFalloff), -lod));
                regularSlotCapacity = checked(regularSlotCapacity + capacity + 1);
            }
            int regularSlots = RegularAxis * RegularAxis * RegularAxis;
            storageContext = GraphicsGeneration;
            regularAddress = AllocateStorage((long)regularSlots * (regularSlotCapacity + RegularHeaderSize), Creator.STRUCTURE_STRIDE_WORD);
            jigsawAddress = AllocateStorage(GetJigsawStorageRecords(generation.StructureSystemSettings.value.WalkRounds), 4);
            regularLookup = new Entry[regularAddress == 0 ? 1 : regularSlots];
            regularRequestData = new RegularCacheRequest[regularLookup.Length];
            regularRequests = new ComputeBuffer(regularLookup.Length, sizeof(uint) * 4);
            InitializeJigsaw();
        }

        private static uint AllocateStorage(long count, int stride) {
            long words = (count + 1) * stride;
            long bufferWords = (long)SystemInfo.maxGraphicsBufferSize / sizeof(uint);
            if (count <= 0 || words > bufferWords || words > int.MaxValue) return 0;
            return storageContext.Memory.AllocateMemoryDirect((int)count, stride);
        }

        internal static void Release() {
            regularRequests?.Release();
            regularRequests = null;
            regularLookup = null;
            regularRequestData = null;
            ReleaseJigsaw();
            if (storageContext != null) {
                storageContext.Memory.ReleaseMemory(regularAddress);
                storageContext.Memory.ReleaseMemory(jigsawAddress);
                storageContext = null;
            }
            regularAddress = jigsawAddress = 0;
        }

        internal static int3 GridCell(int3 position, int gridSize) {
            int3 negative = position >> 31;
            return (position - negative) / gridSize + negative;
        }

        internal static void BindRegularSampler(GraphicsResourceContext context, ComputeShader sampler, int kernel) {
            context.SetBuffer(sampler, kernel, "_RegularCacheRequests", regularRequests);
        }

        internal static void PresetRegularTranscriber(ComputeShader transcriber, Creator.StructureOffsets offsets) {
            if (regularAddress == 0) return;
            regularTranscriber = transcriber;
            var context = storageContext;
            regularStructureCounter = offsets.structureCounter;
            regularStartCounter = offsets.regularCacheStartCounter;
            context.SetInt(transcriber, "regularGridSize", regularGridSize);
            context.SetInt(transcriber, "regularSlotCapacity", regularSlotCapacity);
            context.SetInt(transcriber, "regularHeaderSize", RegularHeaderSize);
            context.SetInt(transcriber, "regularLoDCount", maxLoD + 1);
            context.SetInt(transcriber, "regularCacheAddress", (int)regularAddress);
            context.SetInt(transcriber, "bCOUNT_regular", regularStructureCounter);
            context.SetInt(transcriber, "bCOUNT_beforeRegular", regularStartCounter);
            context.SetInt(transcriber, "bSTART_regular", offsets.structureStart);
            context.SetInt(transcriber, "bSTART_regularLoDs", offsets.regularCacheLoDStart);

            prepareRegularSlots = BindRegular("PrepareRegularSlots", usesScratch: false);
            countRegularPlacements = BindRegular("CountRegularPlacements");
            buildRegularPrefixes = BindRegular("BuildRegularPrefixes", usesScratch: false);
            writeRegularPlacements = BindRegular("WriteRegularPlacements", usesPlacements: true);
            readRegularPlacements = BindRegular("ReadRegularPlacements", usesPlacements: true);
        }

        internal static void PrepareRegular(ComputeShader sampler, int3 min, int3 max, int3 origin, float isoLevel) {
            regularReads = regularWrites = false;
            regularIso = System.BitConverter.SingleToInt32Bits(isoLevel);
            int reach = (maxLoD + 1) * regularGridSize - 1;
            regularFirstCell = GridCell(min - reach, regularGridSize);
            regularSize = GridCell(max, regularGridSize) - regularFirstCell + 1;
            var context = storageContext;
            if (regularAddress != 0 && math.all(regularSize <= RegularAxis)) {
                regularRequestCount = checked(regularSize.x * regularSize.y * regularSize.z);
                for (int i = 0; i < regularRequestCount; i++) {
                    int3 cell = RegularCell(i);
                    int slot = GPUMapManager.HashCoord(cell, RegularAxis);
                    Entry entry = regularLookup[slot];
                    uint resident = entry.Matches(cell, regularIso) ? entry.Levels : 0u;
                    // This cell's LoDs form a contiguous range ending at maxLoD.
                    int lod = 0;
                    while (math.any(cell < GridCell(min - ((lod + 1) * regularGridSize - 1), regularGridSize)))
                        lod++;
                    uint required = (uint)lod + 1u;
                    // Identify can skip checks for placements left of the plan origin.
                    bool complete = math.all(cell * regularGridSize >= origin);
                    bool write = complete && (resident == 0u || required < resident);
                    regularRequestData[i] = new RegularCacheRequest {
                        Slot = (uint)slot, LowestLoDPlusOne = resident,
                        WriteFromLoDPlusOne = write ? required : 0u, RequestedLoDPlusOne = required
                    };
                    regularReads |= resident != 0u;
                    regularWrites |= write;
                }
                if (regularReads || regularWrites) {
                    context.SetBufferData(regularRequests, regularRequestData, 0, 0, regularRequestCount);
                    SetCoord("regularFirstCell", regularFirstCell);
                    SetCoord("regularCellCount", regularSize);
                    SetCoord("regularPlanOrigin", origin);
                    SetCoord("regularClipMin", min - origin);
                    SetCoord("regularClipMax", max - origin);
                }
            }
            context.SetBool(sampler, "readRegularCache", regularReads);

            void SetCoord(string name, int3 value) =>
                context.SetInts(regularTranscriber, name, value.x, value.y, value.z);
        }

        internal static void RestoreRegular() {
            var context = storageContext;
            if (regularReads && regularSlotCapacity > 0) {
                regularTranscriber.GetKernelThreadGroupSizes(readRegularPlacements, out uint threads, out _, out _);
                int groups = (regularSlotCapacity + (int)threads - 1) / (int)threads;
                context.Dispatch(regularTranscriber, readRegularPlacements, groups, regularRequestCount, 1);
            }
            if (regularWrites)
                context.Args.CopyCount(context.Work.Scratch, context.Work.Scratch, regularStructureCounter, regularStartCounter);
        }

        internal static bool RecordsRegular => regularWrites;

        internal static void TranscribeRegular() {
            if (!regularWrites) return;
            var context = storageContext;
            DispatchCells(regularTranscriber, prepareRegularSlots, regularRequestCount);
            DispatchFreshPlacements(countRegularPlacements);
            DispatchCells(regularTranscriber, buildRegularPrefixes, regularRequestCount);
            DispatchFreshPlacements(writeRegularPlacements);

            for (int i = 0; i < regularRequestCount; i++) {
                RegularCacheRequest request = regularRequestData[i];
                if (request.WriteFromLoDPlusOne != 0u)
                    regularLookup[request.Slot] = new Entry { Cell = RegularCell(i), Iso = regularIso, Levels = request.WriteFromLoDPlusOne };
            }

            void DispatchFreshPlacements(int kernel) => context.DispatchIndirect(regularTranscriber, kernel,
                context.Args.CountToArgs(regularTranscriber, context.Work.Scratch, regularStructureCounter, kernel));
        }

        private static int BindRegular(string name, bool usesScratch = true, bool usesPlacements = false) {
            int kernel = ComputeBindings.FindKernel(regularTranscriber, name);
            var context = storageContext;
            context.SetBuffer(regularTranscriber, kernel, "_RegularCacheRequests", regularRequests);
            context.SetBuffer(regularTranscriber, kernel, "_AddressDict", context.Memory.Address);
            ComputeBuffer storage = context.Memory.GetBlockBuffer(regularAddress);
            if (ComputeBindings.SupportsDynamicTypedBindings) {
                context.SetBuffer(regularTranscriber, kernel, "regularCacheOffsets", storage);
                if (usesPlacements)
                    context.SetBuffer(regularTranscriber, kernel, "regularCache", storage);
            } else {
                context.SetBuffer(regularTranscriber, kernel, "regularCacheWords", storage);
            }
            if (usesScratch)
                ComputeBindings.BindShared(context, regularTranscriber, kernel, context.Work.Scratch, "structPoints", "counter");
            return kernel;
        }

        private static void DispatchCells(ComputeShader shader, int kernel, int cellCount) {
            shader.GetKernelThreadGroupSizes(kernel, out uint threads, out _, out _);
            int groupSize = (int)threads;
            GraphicsGeneration.Dispatch(shader, kernel, (cellCount + groupSize - 1) / groupSize, 1, 1);
        }

        private static int3 RegularCell(int index) => regularFirstCell + new int3(
            index / (regularSize.y * regularSize.z), index / regularSize.z % regularSize.y, index % regularSize.z);
    }
}
