using Unity.Mathematics;
using UnityEngine;
using Arterra.Engine.Terrain.Structure.Jigsaw;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Core.Storage {
    internal static partial class GPUStructureManager {
        internal static readonly int WalkCacheSlotCount = Mathf.NextPowerOfTwo(JigsawAxis * JigsawAxis * JigsawAxis);
        private const int WalkCacheBlockerLimit = 24;
        // Match the per-entry record layout in JigsawWalkCache.hlsl.
        private const int WalkCacheHeaders = 6;
        private static int walkCacheStride;
        private static ComputeShader walkCacheShader;
        private static int clearWalkCache, loadWalkCandidates, saveWalkCandidates;

        private static long GetJigsawStorageRecords(int walkRounds) {
            walkCacheStride = checked(WalkCacheHeaders + (math.max(1, walkRounds) + 3) / 4 + WalkCacheBlockerLimit);
            return (long)WalkCacheSlotCount * walkCacheStride;
        }

        private static void InitializeJigsaw() {
            if (jigsawAddress == 0) return;

            walkCacheShader = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/WalkJigsawPaths");
            clearWalkCache = BindWalkCacheKernel("ClearWalkCache", false);
            loadWalkCandidates = BindWalkCacheKernel("LoadWalkCandidates", true);
            saveWalkCandidates = BindWalkCacheKernel("SaveWalkCandidates", true);
        }

        private static void ReleaseJigsaw() {
            walkCacheShader = null;
        }

        private static int BindWalkCacheKernel(string name, bool usesScratch) {
            int kernel = walkCacheShader.FindKernel(name);
            var memory = storageContext.Memory;
            storageContext.SetBuffer(walkCacheShader, kernel, "jigsawCacheWords", memory.GetBlockBuffer(jigsawAddress));
            storageContext.SetBuffer(walkCacheShader, kernel, "_AddressDict", memory.Address);
            if (usesScratch)
                storageContext.SetBuffer(walkCacheShader, kernel, "SharedScratch", storageContext.Work.Scratch);
            return kernel;
        }

        internal static void PresetJigsawWalkCache(Generator.SSystemOffsets offsets, int cellShift,
            int gridOffset, int structureSpan, int transitionOffset) {
            if (walkCacheShader == null) return;

            var context = GraphicsGeneration;
            context.SetInt(walkCacheShader, "walkCacheAddress", (int)jigsawAddress);
            context.SetInt(walkCacheShader, "walkCacheSlots", WalkCacheSlotCount);
            context.SetInt(walkCacheShader, "walkCacheStride", walkCacheStride);
            context.SetInt(walkCacheShader, "walkCacheBlockerLimit", WalkCacheBlockerLimit);
            context.SetInt(walkCacheShader, "walkCacheCellShift", cellShift);
            context.SetInt(walkCacheShader, "walkCacheGridOffset", gridOffset);
            context.SetInt(walkCacheShader, "walkCacheStructureSpan", structureSpan);
            context.SetInt(walkCacheShader, "walkCacheTransitionOffset", transitionOffset);
            context.SetInt(walkCacheShader, "bSTART_walkCacheOwners", offsets.walkCacheOwnersStart);
            walkCacheShader.GetKernelThreadGroupSizes(clearWalkCache, out uint threads, out _, out _);
            // A new generation preset can change terrain, prefabs, or the transition atlas.
            context.Dispatch(walkCacheShader, clearWalkCache, (WalkCacheSlotCount + (int)threads - 1) / (int)threads, 1, 1);
        }

        internal static bool LoadJigsawWalkCandidates(ComputeShader walker, Generator.SSystemOffsets offsets,
            int3 origin, int3 firstCell, int axis, float isoLevel, int coordinateLimit) {
            var context = GraphicsGeneration;
            bool enabled = walkCacheShader != null;
            context.SetInt(walker, "walkCacheEnabled", enabled ? 1 : 0);
            if (!enabled) return false;

            context.SetInt(walker, "walkCacheIso", System.BitConverter.SingleToInt32Bits(isoLevel));
            int sharedLimit = math.all(math.abs((float3)origin) <= coordinateLimit) ? coordinateLimit : 0;
            context.SetInt(walker, "walkCacheCoordinateLimit", sharedLimit);
            context.SetInts(walker, "walkCachePlanOrigin", origin.x, origin.y, origin.z);
            context.SetInts(walker, "walkCacheFirstCell", firstCell.x, firstCell.y, firstCell.z);
            context.SetInt(walker, "numPointsPerAxis", axis);
            context.Work.ClearRange(context.Work.Scratch, WalkCacheSlotCount, offsets.walkCacheOwnersStart);
            DispatchWalkCache(loadWalkCandidates, offsets.anchorPathCounter);
            return true;
        }

        internal static void SaveJigsawWalkCandidates(int missCounter) {
            DispatchWalkCache(saveWalkCandidates, missCounter);
        }

        private static void DispatchWalkCache(int kernel, int counter) {
            var context = GraphicsGeneration;
            context.DispatchIndirect(walkCacheShader, kernel,
                context.Args.CountToArgs(walkCacheShader, context.Work.Scratch, counter, kernel));
        }
    }
}
