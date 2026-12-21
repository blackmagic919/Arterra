using Unity.Mathematics;
using UnityEngine;
using Arterra.Engine.Terrain.Structure.Jigsaw;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Core.Storage {
    internal static partial class GPUStructureManager {
        private const uint Mirror = 1u;
        private const uint Complete = 2u;
        internal const int MaxCapSteps = 6;
        private static ComputeShader jigsawTranscriber;
        private static ComputeBuffer jigsawRequests;
        private static Entry[] jigsawLookup;
        private static uint4[] jigsawRequestData;
        private static Generator.SSystemOffsets jigsawOffsets;
        private static int jigsawStride, jigsawCellCount, jigsawQueryAxis, jigsawIso;
        private static int restoreCachedSockets, replayCachedPlacements;
        private static int prepareJigsawSlots, stageWalkedPaths, stageJigsawCells, transcribeFailedPlacements, transcribeFinalPlacements;
        private static int3 jigsawFirstCell;
        private static bool jigsawActive, jigsawReads;

        // Each range can grow independently when a cell previously held only mirrored paths.
        private static int SurvivorCapacity(int walkRounds) => checked(1 + 6 * (walkRounds + 7 * MaxCapSteps));
        private static int FailureCapacity(int walkRounds) => checked(6 * (walkRounds - 1));

        internal static int MaxCachedWalkPlacements(int cells, int walkRounds) =>
            checked(cells * (SurvivorCapacity(walkRounds) + FailureCapacity(walkRounds)));

        private static long GetJigsawStorageRecords(int walkRounds) {
            int placements = MaxCachedWalkPlacements(1, math.max(1, walkRounds));
            jigsawStride = checked(4 + 6 + placements + (placements + 3) / 4);
            return (long)JigsawAxis * JigsawAxis * JigsawAxis * jigsawStride;
        }

        private static void InitializeJigsaw() {
            int slots = jigsawAddress == 0 ? 1 : JigsawAxis * JigsawAxis * JigsawAxis;
            jigsawLookup = new Entry[slots];
            jigsawRequestData = new uint4[slots];
            jigsawRequests = new ComputeBuffer(slots, sizeof(uint) * 4);
            jigsawTranscriber = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/TranscribeJigsawPaths");
        }

        private static void ReleaseJigsaw() {
            jigsawRequests?.Release();
            jigsawRequests = null;
            jigsawLookup = null;
            jigsawRequestData = null;
        }

        internal static void PresetJigsawTranscriber(ComputeShader writer, int kernel, Generator.SSystemOffsets offsets,
            int binHalfExtent, int binOffset) {
            var context = storageContext;
            BindJigsawStorage(writer, kernel);
            context.SetBuffer(writer, kernel, "_JigsawCacheRequests", jigsawRequests);
            context.SetInt(writer, "structureCacheAddress", (int)jigsawAddress);
            context.SetInt(writer, "jigsawSlotStride", jigsawStride);
            context.SetInt(writer, "cachedSurvivorCapacity", SurvivorCapacity(offsets.WalkRoundCount));
            context.SetInt(writer, "cachedFailureCapacity", FailureCapacity(offsets.WalkRoundCount));

            if (jigsawAddress == 0) return;
            jigsawOffsets = offsets;
            context.SetInt(jigsawTranscriber, "structureCacheAddress", (int)jigsawAddress);
            context.SetInt(jigsawTranscriber, "jigsawCacheEnabled", 1);
            context.SetInt(jigsawTranscriber, "cacheSocketPathsStart", offsets.cacheSocketPathsStart);
            context.SetInt(jigsawTranscriber, "walkRoundCount", offsets.WalkRoundCount);
            context.SetInt(jigsawTranscriber, "jigsawSlotStride", jigsawStride);
            context.SetInt(jigsawTranscriber, "cachedSurvivorCapacity", SurvivorCapacity(offsets.WalkRoundCount));
            context.SetInt(jigsawTranscriber, "cachedFailureCapacity", FailureCapacity(offsets.WalkRoundCount));
            context.SetInt(jigsawTranscriber, "bCOUNT_paths", offsets.anchorPathCounter);
            context.SetInt(jigsawTranscriber, "bCOUNT_dict", offsets.anchorDictCounter);
            context.SetInt(jigsawTranscriber, "bSTART_paths", offsets.anchorPathStart);
            context.SetInt(jigsawTranscriber, "bSTART_dict", offsets.anchorDictStart);
            context.SetInt(jigsawTranscriber, "bSTART_anchors", offsets.anchorsStart);
            context.SetInt(jigsawTranscriber, "bSTART_anchorConnections", offsets.anchorConnectionStart);
            context.SetInt(jigsawTranscriber, "bSTART_stepStates", offsets.stepStatesStart);
            context.SetInt(jigsawTranscriber, "bSTART_walkBinHeads", offsets.walkBinHeadsStart);
            context.SetInt(jigsawTranscriber, "bSTART_walkBinNodes", offsets.walkBinNodesStart);
            context.SetInt(jigsawTranscriber, "walkStepNodeBase", offsets.walkStepNodeBase);
            context.SetInt(jigsawTranscriber, "cachedWalkNodeBase", offsets.cachedWalkNodeBase);
            context.SetInt(jigsawTranscriber, "bCOUNT_cachedWalk", offsets.cachedWalkCounter);
            context.SetInt(jigsawTranscriber, "bCOUNT_cacheWalkSources", offsets.cacheWalkSourceCounter);
            context.SetInt(jigsawTranscriber, "bSTART_cacheWalkSources", offsets.cacheWalkSourcesStart);
            context.SetInt(jigsawTranscriber, "bCOUNT_intermediate", offsets.intermediateStructCounter);
            context.SetInt(jigsawTranscriber, "bSTART_intermediate", offsets.intermediateStructStart);
            context.SetInt(jigsawTranscriber, "structureCapacity", offsets.structureCapacity);
            context.SetInt(jigsawTranscriber, "bCOUNT_final", offsets.finalStructsCounter);
            context.SetInt(jigsawTranscriber, "bSTART_final", offsets.finalStructsStart);
            context.SetInt(jigsawTranscriber, "cacheFinalOwnersStart", offsets.cacheFinalOwnersStart);
            context.SetInt(jigsawTranscriber, "walkBinHalfExtent", binHalfExtent);
            context.SetInt(jigsawTranscriber, "walkBinShift", offsets.walkBinShift);
            context.SetInt(jigsawTranscriber, "oCellOffset", binOffset);

            restoreCachedSockets = BindJigsaw("RestoreCachedSockets", "graphWords", "anchorConnections");
            replayCachedPlacements = BindJigsaw("ReplayCachedPlacements",
                "counters", "graphWords", "walkBinNodes", "intermediateStructures");
            prepareJigsawSlots = BindJigsaw("PrepareJigsawSlots");
            stageWalkedPaths = BindJigsaw("StageWalkedPaths", "counters", "anchorPaths", "walkStates", "graphWords");
            stageJigsawCells = BindJigsaw("StageJigsawCells", "counters", "anchorDict", "anchors", "graphWords");
            transcribeFailedPlacements = BindJigsaw("TranscribeFailedPlacements",
                "counters", "anchorPaths", "graphWords", "walkStates", "walkBinNodes");
            transcribeFinalPlacements = BindJigsaw("TranscribeFinalPlacements",
                "counters", "anchorPaths", "graphWords", "finalStructures");
            if (ComputeBindings.SupportsDynamicTypedBindings) {
                ComputeBuffer storage = context.Memory.GetBlockBuffer(jigsawAddress);
                context.SetBuffer(jigsawTranscriber, replayCachedPlacements, "jigsawCacheOwners", storage);
                context.SetBuffer(jigsawTranscriber, transcribeFailedPlacements, "jigsawCacheOwners", storage);
                context.SetBuffer(jigsawTranscriber, transcribeFinalPlacements, "jigsawCacheOwners", storage);
            }
        }

        internal static bool TranscribesJigsawWinners => jigsawActive;

        internal static void PrepareJigsaw(ComputeShader writer, int3 firstCell, int3 firstGridPosition, int axis,
            int cellSize, int3 origin, int span, int walkPadding, float isoLevel) {
            var context = GraphicsGeneration;
            jigsawActive = jigsawAddress != 0 && axis <= JigsawAxis &&
                MaxCachedWalkPlacements(axis * axis * axis, jigsawOffsets.WalkRoundCount) <= jigsawOffsets.cachedWalkCapacity;
            jigsawReads = false;
            context.SetInt(writer, "jigsawCacheEnabled", jigsawActive ? 1 : 0);
            if (!jigsawActive) return;

            jigsawFirstCell = firstCell;
            jigsawQueryAxis = axis;
            jigsawCellCount = axis * axis * axis;
            jigsawIso = System.BitConverter.SingleToInt32Bits(isoLevel);
            int mirrorReach = (walkPadding + cellSize - 1) / cellSize * cellSize;
            for (int i = 0; i < jigsawCellCount; i++) {
                int3 local = JigsawLocalCell(i);
                int3 cell = firstCell + local;
                int3 lower = firstGridPosition + local * cellSize - origin;
                int slot = GPUMapManager.HashCoord(cell, JigsawAxis);
                Entry entry = jigsawLookup[slot];
                uint resident = entry.Matches(cell, jigsawIso) ? entry.Levels : 0;
                bool interior = math.all(lower >= 0) && math.all(lower + cellSize <= span);
                bool canPublish = math.all(lower >= -mirrorReach) && math.all(lower + cellSize <= span + mirrorReach);
                jigsawRequestData[i] = new uint4((uint)slot, resident, interior ? 1u : 0u, canPublish ? 1u : 0u);
                jigsawReads |= resident != 0;
            }
            context.SetBufferData(jigsawRequests, jigsawRequestData, 0, 0, jigsawCellCount);
            context.SetInts(writer, "cachePlanOrigin", origin.x, origin.y, origin.z);
            context.SetInts(jigsawTranscriber, "cachePlanOrigin", origin.x, origin.y, origin.z);
            context.SetInts(jigsawTranscriber, "cacheFirstAnchorCell", firstCell.x, firstCell.y, firstCell.z);
            context.SetInt(jigsawTranscriber, "numPointsPerAxis", axis);
            context.SetInt(jigsawTranscriber, "anchorCellCount", jigsawCellCount);
            context.SetInt(jigsawTranscriber, "numVoxelsPerChunk", checked(span + 4 * walkPadding));
        }

        internal static void RestoreJigsawConnections() {
            if (!jigsawReads) return;
            DispatchJigsawRows(restoreCachedSockets, jigsawCellCount, 6);
        }

        internal static void RestoreJigsawBlockers(int binsPerAxis) {
            if (!jigsawReads) return;
            var context = GraphicsGeneration;
            context.SetInt(jigsawTranscriber, "walkBinsPerAxis", binsPerAxis);
            context.SetInt(jigsawTranscriber, "replayForEmission", 0);
            DispatchJigsawRows(replayCachedPlacements, MaxCachedWalkPlacements(1, jigsawOffsets.WalkRoundCount), jigsawCellCount);
        }

        internal static void RestoreJigsawPlacements() {
            if (!jigsawReads) return;
            GraphicsGeneration.SetInt(jigsawTranscriber, "replayForEmission", 1);
            DispatchJigsawRows(replayCachedPlacements, SurvivorCapacity(jigsawOffsets.WalkRoundCount), jigsawCellCount);
        }

        internal static void StageJigsawWrites() {
            if (!jigsawActive) return;
            // Failed walk geometry is still available here. Winners are copied after pruning.
            DispatchCells(jigsawTranscriber, prepareJigsawSlots, jigsawCellCount);
            DispatchJigsaw(stageWalkedPaths, jigsawOffsets.anchorPathCounter);
            DispatchJigsaw(stageJigsawCells, jigsawOffsets.anchorDictCounter);
            DispatchJigsaw(transcribeFailedPlacements, jigsawOffsets.cacheWalkSourceCounter);
        }

        internal static void TranscribeJigsaw() {
            if (!jigsawActive) return;
            DispatchJigsaw(transcribeFinalPlacements, jigsawOffsets.finalStructsCounter);
            for (int i = 0; i < jigsawCellCount; i++) {
                uint4 request = jigsawRequestData[i];
                if (request.w == 0) continue;
                jigsawLookup[request.x] = new Entry {
                    Cell = jigsawFirstCell + JigsawLocalCell(i), Iso = jigsawIso,
                    Levels = request.y | Mirror | (request.z == 0 ? 0u : Complete)
                };
            }
        }

        private static int BindJigsaw(string name, params string[] scratch) {
            var context = storageContext;
            int kernel = ComputeBindings.FindKernel(jigsawTranscriber, name);
            if (scratch.Length > 0)
                ComputeBindings.BindShared(context, jigsawTranscriber, kernel, context.Work.Scratch, scratch);
            BindJigsawStorage(jigsawTranscriber, kernel);
            context.SetBuffer(jigsawTranscriber, kernel, "_JigsawCacheRequests", jigsawRequests);
            return kernel;
        }

        private static void BindJigsawStorage(ComputeShader shader, int kernel) {
            var context = storageContext;
            var memory = context.Memory;
            context.SetBuffer(shader, kernel, ComputeBindings.SupportsDynamicTypedBindings ? "jigsawCache" : "jigsawCacheWords",
                jigsawAddress == 0 ? memory.Storage : memory.GetBlockBuffer(jigsawAddress));
            context.SetBuffer(shader, kernel, "jigsawCacheAddresses", memory.Address);
        }

        private static void DispatchJigsaw(int kernel, int counter) {
            var context = GraphicsGeneration;
            context.DispatchIndirect(jigsawTranscriber, kernel,
                context.Args.CountToArgs(jigsawTranscriber, context.Work.Scratch, counter, kernel));
        }

        private static void DispatchJigsawRows(int kernel, int columns, int rows) {
            jigsawTranscriber.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out _);
            GraphicsGeneration.Dispatch(jigsawTranscriber, kernel,
                (columns + (int)x - 1) / (int)x, (rows + (int)y - 1) / (int)y, 1);
        }

        private static int3 JigsawLocalCell(int index) => new int3(
            index / (jigsawQueryAxis * jigsawQueryAxis), index / jigsawQueryAxis % jigsawQueryAxis, index % jigsawQueryAxis);
    }
}
