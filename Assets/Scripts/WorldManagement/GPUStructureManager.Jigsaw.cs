using Unity.Mathematics;
using UnityEngine;
using Arterra.Engine.Terrain.Structure.Jigsaw;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Core.Storage {
    internal static partial class GPUStructureManager {
        internal const int MaxCapSteps = 6;
        private static ComputeShader jigsawTranscriber;
        private static Generator.SSystemOffsets jigsawOffsets;
        private static int jigsawStride, jigsawCellCount;
        private static int restoreCachedSockets, replayCachedPlacements;
        private static int prepareJigsawSlots, stageWalkedPaths, stageJigsawCells;
        private static int transcribeAnchorCapOutcomes, transcribeFinalPlacements;
        private static bool jigsawActive, jigsawHasPublished;

        private static int SurvivorCapacity(int walkRounds) => checked(1 + 6 * (walkRounds + 7 * MaxCapSteps));

        internal static int MaxCachedWalkPlacements(int cells, int walkRounds) =>
            checked(cells * SurvivorCapacity(walkRounds));

        private static long GetJigsawStorageRecords(int walkRounds) {
            int placements = MaxCachedWalkPlacements(1, math.max(1, walkRounds));
            jigsawStride = checked(4 + 6 + placements + (placements + 3) / 4);
            return (long)JigsawAxis * JigsawAxis * JigsawAxis * jigsawStride;
        }

        private static void InitializeJigsaw() {
            jigsawTranscriber = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/TranscribeJigsawPaths");
            if (jigsawAddress == 0) return;

            int slots = JigsawAxis * JigsawAxis * JigsawAxis;
            var context = storageContext;
            int clear = jigsawTranscriber.FindKernel("ClearJigsawSlots");
            BindJigsawStorage(jigsawTranscriber, clear);
            context.SetInt(jigsawTranscriber, "structureCacheAddress", (int)jigsawAddress);
            context.SetInt(jigsawTranscriber, "jigsawSlotStride", jigsawStride);
            context.SetInt(jigsawTranscriber, "jigsawCacheAxis", JigsawAxis);
            context.SetInt(jigsawTranscriber, "cacheSlotCount", slots);
            DispatchCells(jigsawTranscriber, clear, slots);
        }

        private static void ReleaseJigsaw() {
            jigsawHasPublished = false;
        }

        internal static void PresetJigsawTranscriber(ComputeShader writer, int kernel, Generator.SSystemOffsets offsets,
            int binHalfExtent, int binOffset) {
            var context = storageContext;
            BindJigsawStorage(writer, kernel);
            context.SetInt(writer, "structureCacheAddress", (int)jigsawAddress);
            context.SetInt(writer, "jigsawSlotStride", jigsawStride);
            context.SetInt(writer, "jigsawCacheAxis", JigsawAxis);
            context.SetInt(writer, "cachedSurvivorCapacity", SurvivorCapacity(offsets.WalkRoundCount));

            if (jigsawAddress == 0) return;
            jigsawOffsets = offsets;
            context.SetInt(jigsawTranscriber, "structureCacheAddress", (int)jigsawAddress);
            context.SetInt(jigsawTranscriber, "jigsawCacheEnabled", 1);
            context.SetInt(jigsawTranscriber, "cacheSocketPathsStart", offsets.cacheSocketPathsStart);
            context.SetInt(jigsawTranscriber, "walkRoundCount", offsets.WalkRoundCount);
            context.SetInt(jigsawTranscriber, "jigsawSlotStride", jigsawStride);
            context.SetInt(jigsawTranscriber, "cachedSurvivorCapacity", SurvivorCapacity(offsets.WalkRoundCount));
            context.SetInt(jigsawTranscriber, "bCOUNT_paths", offsets.anchorPathCounter);
            context.SetInt(jigsawTranscriber, "bCOUNT_dict", offsets.anchorDictCounter);
            context.SetInt(jigsawTranscriber, "bSTART_paths", offsets.anchorPathStart);
            context.SetInt(jigsawTranscriber, "bSTART_dict", offsets.anchorDictStart);
            context.SetInt(jigsawTranscriber, "bSTART_anchors", offsets.anchorsStart);
            context.SetInt(jigsawTranscriber, "bSTART_anchorConnections", offsets.anchorConnectionStart);
            context.SetInt(jigsawTranscriber, "bSTART_caps", offsets.socketCapStart);
            context.SetInt(jigsawTranscriber, "bCOUNT_caps", offsets.socketCapCounter);
            context.SetInt(jigsawTranscriber, "capCapacity", offsets.capCapacity);
            context.SetInt(jigsawTranscriber, "bCOUNT_residentCells", offsets.cacheResidentCounter);
            context.SetInt(jigsawTranscriber, "bSTART_residentCells", offsets.cacheResidentCellsStart);
            context.SetInt(jigsawTranscriber, "bSTART_walkBinHeads", offsets.walkBinHeadsStart);
            context.SetInt(jigsawTranscriber, "bSTART_walkBinNodes", offsets.walkBinNodesStart);
            context.SetInt(jigsawTranscriber, "walkStepNodeBase", offsets.walkStepNodeBase);
            context.SetInt(jigsawTranscriber, "cachedWalkNodeBase", offsets.cachedWalkNodeBase);
            context.SetInt(jigsawTranscriber, "bCOUNT_cachedWalk", offsets.cachedWalkCounter);
            context.SetInt(jigsawTranscriber, "bCOUNT_intermediate", offsets.intermediateStructCounter);
            context.SetInt(jigsawTranscriber, "bSTART_intermediate", offsets.intermediateStructStart);
            context.SetInt(jigsawTranscriber, "structureCapacity", offsets.structureCapacity);
            context.SetInt(jigsawTranscriber, "bCOUNT_final", offsets.finalStructsCounter);
            context.SetInt(jigsawTranscriber, "bSTART_final", offsets.finalStructsStart);
            context.SetInt(jigsawTranscriber, "cacheFinalOwnersStart", offsets.cacheFinalOwnersStart);
            context.SetInt(jigsawTranscriber, "walkBinHalfExtent", binHalfExtent);
            context.SetInt(jigsawTranscriber, "walkBinShift", offsets.walkBinShift);
            context.SetInt(jigsawTranscriber, "oCellOffset", binOffset);

            restoreCachedSockets = BindJigsaw("RestoreCachedSockets");
            replayCachedPlacements = BindJigsaw("ReplayCachedPlacements");
            prepareJigsawSlots = BindJigsaw("PrepareJigsawSlots");
            stageWalkedPaths = BindJigsaw("StageWalkedPaths");
            stageJigsawCells = BindJigsaw("StageJigsawCells");
            transcribeAnchorCapOutcomes = BindJigsaw("TranscribeAnchorCapOutcomes");
            transcribeFinalPlacements = BindJigsaw("TranscribeFinalPlacements");
        }

        internal static bool TranscribesJigsawWinners => jigsawActive;

        internal static void PrepareJigsaw(ComputeShader writer, int3 firstCell, int3 firstGridPosition, int axis,
            int cellSize, int3 origin, int span, int walkPadding, float isoLevel) {
            var context = GraphicsGeneration;
            jigsawCellCount = checked(axis * axis * axis);
            jigsawActive = jigsawAddress != 0 && axis <= JigsawAxis &&
                MaxCachedWalkPlacements(jigsawCellCount, jigsawOffsets.WalkRoundCount) <= jigsawOffsets.cachedWalkCapacity;
            context.SetInt(writer, "jigsawCacheEnabled", jigsawActive ? 1 : 0);
            if (!jigsawActive) return;

            int iso = System.BitConverter.SingleToInt32Bits(isoLevel);
            int3 firstCellInPlan = firstGridPosition - origin;
            int cacheWritePadding = 2 * ((walkPadding + cellSize - 1) / cellSize) * cellSize;
            context.SetInt(writer, "cacheIso", iso);
            context.SetInts(jigsawTranscriber, "planOrigin", origin.x, origin.y, origin.z);
            context.SetInts(jigsawTranscriber, "firstAnchorCell", firstCell.x, firstCell.y, firstCell.z);
            context.SetInts(jigsawTranscriber, "firstCellInPlan", firstCellInPlan.x, firstCellInPlan.y, firstCellInPlan.z);
            context.SetInt(jigsawTranscriber, "cacheCellSize", cellSize);
            context.SetInt(jigsawTranscriber, "cacheWritePadding", cacheWritePadding);
            context.SetInt(jigsawTranscriber, "cachePlanSpan", span);
            context.SetInt(jigsawTranscriber, "cacheIso", iso);
            context.SetInt(jigsawTranscriber, "numPointsPerAxis", axis);
            context.SetInt(jigsawTranscriber, "anchorCellCount", jigsawCellCount);
            context.SetInt(jigsawTranscriber, "numVoxelsPerChunk", checked(span + 4 * walkPadding));
        }

        internal static void RestoreJigsawConnections() {
            if (!jigsawActive || !jigsawHasPublished) return;
            DispatchCells(jigsawTranscriber, restoreCachedSockets, jigsawCellCount);
        }

        internal static void RestoreJigsawBlockers(int binsPerAxis) {
            if (!jigsawActive || !jigsawHasPublished) return;
            var context = GraphicsGeneration;
            context.SetInt(jigsawTranscriber, "walkBinsPerAxis", binsPerAxis);
            context.SetInt(jigsawTranscriber, "replayForEmission", 0);
            context.DispatchIndirect(jigsawTranscriber, replayCachedPlacements,
                context.Args.CountToArgs(1, context.Work.Scratch, jigsawOffsets.cacheResidentCounter));
        }

        internal static void RestoreJigsawPlacements() {
            if (!jigsawActive || !jigsawHasPublished) return;
            var context = GraphicsGeneration;
            context.SetInt(jigsawTranscriber, "replayForEmission", 1);
            context.DispatchIndirect(jigsawTranscriber, replayCachedPlacements,
                context.Args.CountToArgs(1, context.Work.Scratch, jigsawOffsets.cacheResidentCounter));
        }

        internal static void StageJigsawWrites() {
            if (!jigsawActive) return;
            // Record socket outcomes after culling. Rejected walks carry no geometry.
            DispatchJigsaw(prepareJigsawSlots, jigsawOffsets.anchorDictCounter);
            DispatchJigsaw(stageWalkedPaths, jigsawOffsets.anchorPathCounter);
            DispatchJigsaw(stageJigsawCells, jigsawOffsets.anchorDictCounter);
        }

        internal static void TranscribeJigsaw() {
            if (!jigsawActive) return;
            DispatchJigsaw(transcribeAnchorCapOutcomes, jigsawOffsets.socketCapCounter);
            DispatchJigsaw(transcribeFinalPlacements, jigsawOffsets.finalStructsCounter);
            jigsawHasPublished = true;
        }

        private static int BindJigsaw(string name) {
            var context = storageContext;
            int kernel = jigsawTranscriber.FindKernel(name);
            context.SetBuffer(jigsawTranscriber, kernel, "SharedScratch", context.Work.Scratch);
            BindJigsawStorage(jigsawTranscriber, kernel);
            return kernel;
        }

        private static void BindJigsawStorage(ComputeShader shader, int kernel) {
            var context = storageContext;
            var memory = context.Memory;
            context.SetBuffer(shader, kernel, "jigsawCacheWords",
                jigsawAddress == 0 ? memory.Storage : memory.GetBlockBuffer(jigsawAddress));
            context.SetBuffer(shader, kernel, "_AddressDict", memory.Address);
        }

        private static void DispatchJigsaw(int kernel, int counter) {
            var context = GraphicsGeneration;
            context.DispatchIndirect(jigsawTranscriber, kernel,
                context.Args.CountToArgs(jigsawTranscriber, context.Work.Scratch, counter, kernel));
        }

    }
}
