using Arterra.Configuration;
using Arterra.Data.Structure.Jigsaw;
using Arterra.Utils;
using Arterra.Core.Storage;
using Arterra.Editor;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Serialization;
using Newtonsoft.Json;
using System;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Data.Structure.Jigsaw {
    [Serializable]
    public class StructureSystem {
        //Warning don't make this too small or memory overflow
        public int CellSizeFactor = 4;
        public int MaxConnectionDist = 64;
        [Min(1)]
        [Tooltip("Number of candidate positions tested per jigsaw cell.")]
        public int AnchorSamplesPerCell = 16;
        [Min(1)]
        [Tooltip("Maximum number of pieces the jigsaw walker can place per path.")]
        public int WalkRounds = 8;
        [Min(0f)]
        [Tooltip("Extra depth below the surface biome cutoff when sampling structure system anchors.")]
        public float AdditionalSurfacePenetrationDepth = 4f;

        [RegistryReference("Noise")]
        public string coarseSSystemNoise;
        [RegistryReference("Noise")]
        public string fineSSystemNoise;
        [JsonIgnore]
        public int CoarseSSystemNoise => Config.CURRENT.Generation.Noise.RetrieveIndex(coarseSSystemNoise);
        [JsonIgnore]
        public int FineSSystemNoise => Config.CURRENT.Generation.Noise.RetrieveIndex(fineSSystemNoise);
        [JsonIgnore]
        public int CellSize => 1 << CellSizeFactor;
        public int MaxSystemLoD = 2;
        [FormerlySerializedAs("PathColoringBinSize")]
        public int StructureColoringBinSize = 8;
    }
}

namespace Arterra.Engine.Terrain.Structure.Jigsaw {
public static class Generator {
    public static SSystemOffsets offsets;
    private static ComputeShader AnchorSampler;
    private static ComputeShader GraphConnector;
    private static ComputeShader PathWalker;
    private static ComputeShader StructureEmitter;
    private static ComputeShader StructurePostProcess;

    private static StructureSystem jigsaw => Config.CURRENT.Generation.Structures.value.StructureSystemSettings;

    static Generator() {
        AnchorSampler = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/SampleAnchors");
        GraphConnector = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/GraphConnector");
        PathWalker = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/WalkJigsawPaths");
        StructureEmitter = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/EmitJigsawStructures");
        StructurePostProcess = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSystem/StructurePostProcess");
    }

    private const int AVG_STRUCTS_PER_PATH = 3;
    private const int ROUTE_WORDS_PER_PATH = 13;
    private const int TERRAIN_WORDS_PER_PATH = 6;
    private const int CANDIDATE_WORDS = 3;
    private const int WALK_BIN_NODE_WORDS = 7;
    // Fallback terrain testing dispatches one group per failed path.
    private const int MAX_FALLBACK_GROUPS = 65535;
    private const int ANCHOR_COLORS = 8;
    private const int ANCHOR_WORDS = 5;
    private const int SOCKET_CAP_WORDS = 4;
    // A socket owns one word with a four-bit inbox for each of its nominated edges.
    private const int MAX_GRAPH_CHOICES = 8;

    private static int AnchorGridOffset => -2 * jigsaw.MaxConnectionDist;

    // The socket graph gets two connection distances of padding on both sides.
    private static int PaddedSpan(int span) => checked(span - 2 * AnchorGridOffset);

    // Allow one more cell when a planning origin can land inside an anchor cell.
    private static int AnchorAxisCapacity(int span, int tileSize) =>
        Mathf.CeilToInt((float)PaddedSpan(span) / jigsaw.CellSize) + (tileSize % jigsaw.CellSize == 0 ? 0 : 1);

    private static int AnchorCellsPerColor(int cellsPerAxis) {
        int colorAxis = (cellsPerAxis + 1) / 2;
        return checked(colorAxis * colorAxis * colorAxis);
    }

    internal static int MaxStructuresForDepth(int chunkSize, int depth) {
        int planAxis = checked(chunkSize * (1 << Mathf.Min(depth, jigsaw.MaxSystemLoD)));
        int cells = AnchorAxisCapacity(planAxis, chunkSize);
        return checked(cells * cells * cells * 6 * AVG_STRUCTS_PER_PATH);
    }

    public static void Initialize() {
        Structure.Creator structureCreator = new();
        GraphicsResourceContext gpuContext = structureCreator.GetGraphicsContext();
        Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain.value;

        int originOffset = AnchorGridOffset;
        int maxChunkSize = rSettings.mapChunkSize * (1 << jigsaw.MaxSystemLoD);
        int binHalfExtent = StructSystem.MaxStructureSpan / 2;
        int minBinSize = math.max(jigsaw.StructureColoringBinSize, binHalfExtent);
        int walkBinShift = math.tzcnt((uint)Mathf.NextPowerOfTwo(minBinSize));
        int postBinShift = math.max(walkBinShift, math.tzcnt((uint)jigsaw.CellSize));
        offsets = new SSystemOffsets(maxChunkSize, jigsaw.MaxConnectionDist, 0,
            AnchorAxisCapacity(maxChunkSize, rSettings.mapChunkSize), gpuContext.Work.Scratch.count,
            StructSystem.MaxStepCandidatesPerTip, math.max(1, jigsaw.AnchorSamplesPerCell), walkBinShift, postBinShift, jigsaw.WalkRounds);

        void BindScratch(ComputeShader shader, string kernelName, params string[] typedBindings) {
            int kernel = ComputeBindings.FindKernel(shader, kernelName);
            ComputeBindings.BindShared(gpuContext, shader, kernel, gpuContext.Work.Scratch, typedBindings);
        }

        void BindWalkBins(ComputeShader shader) {
            gpuContext.SetInt(shader, "bSTART_walkBinHeads", offsets.walkBinHeadsStart);
            gpuContext.SetInt(shader, "bSTART_walkBinNodes", offsets.walkBinNodesStart);
            gpuContext.SetInt(shader, "walkStepNodeBase", offsets.walkStepNodeBase);
            gpuContext.SetInt(shader, "cachedWalkNodeBase", offsets.cachedWalkNodeBase);
            gpuContext.SetInt(shader, "walkBinHalfExtent", binHalfExtent);
            gpuContext.SetInt(shader, "walkBinShift", offsets.walkBinShift);
        }

        BindScratch(AnchorSampler, "SamplePoints", "anchors");
        BindScratch(AnchorSampler, "AnalyzeAnchorCandidates", "counters", "anchors", "anchorWords");
        BindScratch(AnchorSampler, "ElectAnchors", "counters", "anchors", "anchorWords");
        BindScratch(AnchorSampler, "WriteAnchors", "counters", "anchors", "anchorWords", "anchorDict");
        GPUStructureManager.PresetJigsawTranscriber(AnchorSampler, ComputeBindings.FindKernel(AnchorSampler, "WriteAnchors"),
            offsets, binHalfExtent, originOffset);

        gpuContext.SetInt(AnchorSampler, "coarseSSystemNoise", jigsaw.CoarseSSystemNoise);
        gpuContext.SetInt(AnchorSampler, "fineSSystemNoise", jigsaw.FineSSystemNoise);
        gpuContext.SetInt(AnchorSampler, "cellSize", jigsaw.CellSize);
        gpuContext.SetInt(AnchorSampler, "bSTART_anchors", offsets.anchorsStart);
        gpuContext.SetInt(AnchorSampler, "anchorGridOffset", originOffset);
        gpuContext.SetInt(AnchorSampler, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(AnchorSampler, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(AnchorSampler, "samplesPerCell", offsets.anchorSamplesPerCell);
        gpuContext.SetInt(AnchorSampler, "bSTART_anchorCandidates", offsets.anchorCandidatesStart);
        gpuContext.SetInt(AnchorSampler, "bSTART_anchorColorCounts", offsets.anchorColorCounterStart);
        gpuContext.SetInt(AnchorSampler, "bSTART_anchorColorLists", offsets.anchorColorListsStart);
        gpuContext.SetInt(AnchorSampler, "bSTART_anchorWinners", offsets.anchorWinnersStart);
        gpuContext.SetInt(AnchorSampler, "anchorColorCapacity", offsets.anchorColorCapacity);
        structureCreator.SetStructIDSettings(AnchorSampler, jigsaw.AdditionalSurfacePenetrationDepth);

        BindScratch(GraphConnector, "PrepareSocketTips", "counters", "anchorDict", "anchors", "graphTips", "graphWords");
        BindScratch(GraphConnector, "ProposeSocketEdges", "counters", "anchorDict", "anchors", "graphTips", "graphPairs", "graphWords");
        BindScratch(GraphConnector, "BuildSocketEdges", "counters", "anchorDict", "graphPairs", "graphEdges", "graphWords");
        BindScratch(GraphConnector, "SortSocketEdges", "counters", "anchorDict", "graphEdges", "graphWords");
        BindScratch(GraphConnector, "ResolveSocketEdges",
            "counters", "anchorDict", "anchors", "graphPairs", "graphEdges", "graphWords", "anchorPaths");

        gpuContext.SetInt(GraphConnector, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(GraphConnector, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(GraphConnector, "cellSize", jigsaw.CellSize);
        gpuContext.SetInt(GraphConnector, "neighborCellRadius", (jigsaw.MaxConnectionDist + jigsaw.CellSize - 1) / jigsaw.CellSize);
        gpuContext.SetInt(GraphConnector, "reachabilityRadius", jigsaw.MaxConnectionDist);
        gpuContext.SetInt(GraphConnector, "pathfindingMin", -jigsaw.MaxConnectionDist);
        gpuContext.SetInt(GraphConnector, "walkRoundCount", offsets.WalkRoundCount);
        gpuContext.SetInt(GraphConnector, "bSTART_anchors", offsets.anchorsStart);
        gpuContext.SetInt(GraphConnector, "bCOUNT_paths", offsets.anchorPathCounter);
        gpuContext.SetInt(GraphConnector, "bSTART_paths", offsets.anchorPathStart);
        gpuContext.SetInt(GraphConnector, "graphChoices", offsets.graphChoices);
        gpuContext.SetInt(GraphConnector, "bSTART_graphHeads", offsets.graphHeadsStart);
        gpuContext.SetInt(GraphConnector, "bSTART_graphStates", offsets.graphStatesStart);
        gpuContext.SetInt(GraphConnector, "bSTART_graphTips", offsets.graphTipsStart);
        gpuContext.SetInt(GraphConnector, "bSTART_graphPairs", offsets.graphPairsStart);
        gpuContext.SetInt(GraphConnector, "bSTART_graphEdges", offsets.graphEdgesStart);
        gpuContext.SetInt(GraphConnector, "bSTART_graphLinks", offsets.graphLinksStart);
        gpuContext.SetInt(GraphConnector, "cacheSocketPathsStart", offsets.cacheSocketPathsStart);

        BindScratch(PathWalker, "BinWalkAnchors", "counters", "anchorDict", "anchors", "graphWords", "walkBinNodes", "anchorConnections");
        BindScratch(PathWalker, "ProposeSteps",
            "counters", "anchorPaths", "anchors", "walkQueues", "walkRoutes", "walkTerrain", "walkStates", "walkCandidates", "graphWords");
        BindScratch(PathWalker, "TestFirstTerrain",
            "counters", "walkQueues", "walkRoutes", "walkTerrain", "walkCandidates", "graphWords", "walkBinNodes");
        BindScratch(PathWalker, "TestRemainingTerrain",
            "walkQueues", "walkRoutes", "walkTerrain", "walkCandidates", "graphWords", "walkBinNodes");
        BindScratch(PathWalker, "ResolveSteps",
            "counters", "walkQueues", "walkRoutes", "walkTerrain", "walkStates", "walkCandidates", "graphWords", "walkBinNodes");

        gpuContext.SetInt(PathWalker, "bCOUNT_paths", offsets.anchorPathCounter);
        gpuContext.SetInt(PathWalker, "bCOUNT_cacheWalkSources", offsets.cacheWalkSourceCounter);
        gpuContext.SetInt(PathWalker, "bSTART_cacheWalkSources", offsets.cacheWalkSourcesStart);
        gpuContext.SetInt(PathWalker, "walkRoundCount", offsets.WalkRoundCount);
        gpuContext.SetInt(PathWalker, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(PathWalker, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(PathWalker, "bSTART_paths", offsets.anchorPathStart);
        gpuContext.SetInt(PathWalker, "bSTART_anchors", offsets.anchorsStart);
        gpuContext.SetInt(PathWalker, "bSTART_anchorConnections", offsets.anchorConnectionStart);
        gpuContext.SetInt(PathWalker, "bCOUNT_stepQueues", offsets.stepQueueCounter);
        gpuContext.SetInts(PathWalker, "bSTART_stepQueues", offsets.stepQueuesStart.x, offsets.stepQueuesStart.y);
        gpuContext.SetInt(PathWalker, "bSTART_stepRoutes", offsets.stepRoutesStart);
        gpuContext.SetInt(PathWalker, "bSTART_stepTerrain", offsets.stepTerrainStart);
        gpuContext.SetInt(PathWalker, "bSTART_stepStates", offsets.stepStatesStart);
        gpuContext.SetInt(PathWalker, "bSTART_stepCandidates", offsets.stepCandidatesStart);
        gpuContext.SetInt(PathWalker, "bSTART_stepFallbacks", offsets.stepFallbacksStart);
        gpuContext.SetInt(PathWalker, "stepPathsPerBatch", offsets.stepPathsPerBatch);
        gpuContext.SetInt(PathWalker, "stepCandidatesPerTip", StructSystem.MaxStepCandidatesPerTip);
        gpuContext.SetInt(PathWalker, "reachabilityRadius", jigsaw.MaxConnectionDist);
        BindWalkBins(PathWalker);
        gpuContext.SetInt(PathWalker, "oCellOffset", originOffset);
        structureCreator.SetStructIDSettings(PathWalker);

        BindScratch(StructureEmitter, "EmitPaths",
            "counters", "anchorPaths", "anchors", "anchorConnections", "SocketCaps", "intermediateStructures", "walkStates");
        BindScratch(StructureEmitter, "EmitAnchors",
            "counters", "anchorDict", "anchors", "anchorConnections", "SocketCaps", "intermediateStructures");
        BindScratch(StructureEmitter, "EmitSocketCaps",
            "counters", "SocketCaps", "intermediateStructures", "graphWords", "walkBinNodes", "anchorPaths");
        BindWalkBins(StructureEmitter);

        gpuContext.SetInt(StructureEmitter, "bCOUNT_paths", offsets.anchorPathCounter);
        gpuContext.SetInt(StructureEmitter, "walkRoundCount", offsets.WalkRoundCount);
        gpuContext.SetInt(StructureEmitter, "bSTART_paths", offsets.anchorPathStart);
        gpuContext.SetInt(StructureEmitter, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(StructureEmitter, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(StructureEmitter, "bSTART_anchors", offsets.anchorsStart);
        gpuContext.SetInt(StructureEmitter, "bSTART_anchorConnections", offsets.anchorConnectionStart);
        gpuContext.SetInt(StructureEmitter, "bSTART_stepStates", offsets.stepStatesStart);
        gpuContext.SetInt(StructureEmitter, "bCOUNT_struct", offsets.intermediateStructCounter);
        gpuContext.SetInt(StructureEmitter, "bSTART_struct", offsets.intermediateStructStart);
        gpuContext.SetInt(StructureEmitter, "structureCapacity", offsets.structureCapacity);
        gpuContext.SetInt(StructureEmitter, "oCellOffset", originOffset);
        gpuContext.SetInt(StructureEmitter, "bSTART_capCounts", offsets.socketCapCounter);
        gpuContext.SetInt(StructureEmitter, "bSTART_caps", offsets.socketCapStart);
        gpuContext.SetInt(StructureEmitter, "capCapacity", offsets.capCapacity);
        gpuContext.SetInt(StructureEmitter, "maxCapSteps", GPUStructureManager.MaxCapSteps);
        structureCreator.SetStructIDSettings(StructureEmitter);

        BindScratch(StructurePostProcess, "BuildStructureBins",
            "counters", "intermediateStructures", "graphWords");
        BindScratch(StructurePostProcess, "CalculateMinDepths",
            "counters", "intermediateStructures", "graphWords", "anchorPaths", "SocketCaps", "anchorConnections");
        BindScratch(StructurePostProcess, "EmitFinalStructures",
            "counters", "intermediateStructures", "finalStructures", "anchorPaths", "SocketCaps", "anchorConnections", "graphWords");

        gpuContext.SetInt(StructurePostProcess, "bCOUNT_final", offsets.finalStructsCounter);
        gpuContext.SetInt(StructurePostProcess, "bSTART_binHeads", offsets.postBinHeadsStart);
        gpuContext.SetInt(StructurePostProcess, "bSTART_binLinks", offsets.postBinLinksStart);
        gpuContext.SetInt(StructurePostProcess, "binShift", offsets.postBinShift);
        gpuContext.SetInt(StructurePostProcess, "binHalfExtent", binHalfExtent);
        gpuContext.SetInt(StructurePostProcess, "bSTART_caps", offsets.socketCapStart);
        gpuContext.SetInt(StructurePostProcess, "bSTART_paths", offsets.anchorPathStart);
        gpuContext.SetInt(StructurePostProcess, "bSTART_anchorConnections", offsets.anchorConnectionStart);
        gpuContext.SetInt(StructurePostProcess, "cacheFinalOwnersStart", offsets.cacheFinalOwnersStart);
        gpuContext.SetInt(StructurePostProcess, "bCOUNT_intermediate", offsets.intermediateStructCounter);
        gpuContext.SetInt(StructurePostProcess, "bSTART_intermediate", offsets.intermediateStructStart);
        gpuContext.SetInt(StructurePostProcess, "oCellOffset", originOffset);
        gpuContext.SetInt(StructurePostProcess, "bSTART_final", offsets.finalStructsStart);
    }

    public static bool PlanStructureSystems(int3 planOrigin, int span, int depth, float isoLevel) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        if (depth > jigsaw.MaxSystemLoD) return false;

        gpuContext.SetFloat(AnchorSampler, ShaderIDProps.IsoLevel, isoLevel);
        gpuContext.SetFloat(PathWalker, ShaderIDProps.IsoLevel, isoLevel);
        gpuContext.SetFloat(StructureEmitter, ShaderIDProps.IsoLevel, isoLevel);

        int counterStart = offsets.countersRange.x;
        int counterEnd = offsets.countersRange.y;
        gpuContext.Work.ClearRange(
            gpuContext.Work.Scratch,
            counterEnd - counterStart,
            counterStart
        );
        int paddedSpan = PaddedSpan(span);
        int cellSize = jigsaw.CellSize;
        int3 cellRemainder = ((planOrigin % cellSize) + cellSize) % cellSize;
        int3 firstAnchorCell = (planOrigin - cellRemainder) / cellSize;
        int3 firstAnchorGridPosition = firstAnchorCell * cellSize + AnchorGridOffset;
        int numCellsPerAxis = Mathf.CeilToInt((float)(paddedSpan + math.cmax(cellRemainder)) / cellSize);

        GPUStructureManager.PrepareJigsaw(AnchorSampler, firstAnchorCell, firstAnchorGridPosition,
            numCellsPerAxis, cellSize, planOrigin, span, jigsaw.MaxConnectionDist, isoLevel);
        SampleSystemAnchors(planOrigin, firstAnchorCell, numCellsPerAxis);
        ConnectGraphAnchors(firstAnchorGridPosition, numCellsPerAxis, span);
        WalkPaths(planOrigin, paddedSpan, numCellsPerAxis);
        GPUStructureManager.RestoreJigsawPlacements();
        GPUStructureManager.StageJigsawWrites();
        EmitStructures(planOrigin, paddedSpan);
        PruneIntersectionsAndEmitFinalStructures(planOrigin, paddedSpan);
        GPUStructureManager.TranscribeJigsaw();

        gpuContext.Work.CopyBufferRegion(
            Generator.offsets.finalStructsCounter,
            Generator.offsets.finalStructsStart,
            Structure.Creator.offsets.structureCounter,
            Structure.Creator.offsets.structureStart,
            Creator.STRUCTURE_STRIDE_WORD
        );
        return true;
    }

    private static void SampleSystemAnchors(int3 planOrigin, int3 firstAnchorCell, int numCellsPerAxis) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        int cellCount = checked(numCellsPerAxis * numCellsPerAxis * numCellsPerAxis);
        gpuContext.Work.ClearRange(gpuContext.Work.Scratch, cellCount, offsets.anchorWinnersStart);
        gpuContext.SetInts(AnchorSampler, "planOrigin", planOrigin.x, planOrigin.y, planOrigin.z);
        gpuContext.SetInts(AnchorSampler, "firstAnchorCell", firstAnchorCell.x, firstAnchorCell.y, firstAnchorCell.z);
        gpuContext.SetInt(AnchorSampler, "numPointsPerAxis", numCellsPerAxis);
        gpuContext.Work.SetSampleData(AnchorSampler, (float3)planOrigin, 1);

        int sample = ComputeBindings.FindKernel(AnchorSampler, "SamplePoints");
        int sampleGroups = AnchorDispatchGroups(sample, numCellsPerAxis);
        gpuContext.Dispatch(AnchorSampler, sample, sampleGroups, sampleGroups, sampleGroups);

        int candidateCount = checked(cellCount * offsets.anchorSamplesPerCell);
        gpuContext.SetInt(AnchorSampler, "anchorCandidateCount", candidateCount);
        int analyze = ComputeBindings.FindKernel(AnchorSampler, "AnalyzeAnchorCandidates");
        gpuContext.Dispatch(AnchorSampler, analyze, AnchorDispatchGroups(analyze, candidateCount), 1, 1);

        int elect = ComputeBindings.FindKernel(AnchorSampler, "ElectAnchors");
        int colorGroups = AnchorDispatchGroups(elect, AnchorCellsPerColor(numCellsPerAxis) * offsets.anchorSamplesPerCell);
        for (int color = 0; color < ANCHOR_COLORS; color++) {
            gpuContext.SetInt(AnchorSampler, "anchorColor", color);
            gpuContext.Dispatch(AnchorSampler, elect, colorGroups, 1, 1);
        }

        gpuContext.SetInt(AnchorSampler, "anchorCellCount", cellCount);
        int write = ComputeBindings.FindKernel(AnchorSampler, "WriteAnchors");
        gpuContext.Dispatch(AnchorSampler, write, AnchorDispatchGroups(write, cellCount), 1, 1);
    }

    private static int AnchorDispatchGroups(int kernel, int itemCount) {
        AnchorSampler.GetKernelThreadGroupSizes(kernel, out uint threads, out _, out _);
        return (itemCount + (int)threads - 1) / (int)threads;
    }

    private static void ConnectGraphAnchors(int3 firstAnchorGridPosition, int numCellsPerAxis, int span) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.SetInts(GraphConnector, "firstAnchorGridPosition",
            firstAnchorGridPosition.x, firstAnchorGridPosition.y, firstAnchorGridPosition.z);
        gpuContext.SetInt(GraphConnector, "numPointsPerAxis", numCellsPerAxis);
        gpuContext.SetInt(GraphConnector, "pathfindingMax", checked(span + jigsaw.MaxConnectionDist));

        DispatchCounted(GraphConnector, "PrepareSocketTips", offsets.anchorDictCounter);
        GPUStructureManager.RestoreJigsawConnections();
        DispatchCounted(GraphConnector, "ProposeSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "BuildSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "SortSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "ResolveSocketEdges", offsets.anchorDictCounter);
    }

    private static void WalkPaths(int3 planOrigin, int paddedSpan, int numCellsPerAxis) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.Work.SetSampleData(PathWalker, (float3)planOrigin, 1);
        gpuContext.SetBool(PathWalker, "recordCacheWalkSources", GPUStructureManager.TranscribesJigsawWinners);

        int binsPerAxis = BinsPerAxis(paddedSpan, offsets.walkBinShift);
        gpuContext.SetInt(PathWalker, "walkBinsPerAxis", binsPerAxis);
        ComputeBuffer scratch = gpuContext.Work.Scratch;
        gpuContext.Work.ClearRange(scratch, checked(binsPerAxis * binsPerAxis * binsPerAxis), offsets.walkBinHeadsStart);
        DispatchCounted(PathWalker, "BinWalkAnchors", offsets.anchorDictCounter);
        GPUStructureManager.RestoreJigsawBlockers(binsPerAxis);

        int propose = ComputeBindings.FindKernel(PathWalker, "ProposeSteps");
        int testFirstTerrain = ComputeBindings.FindKernel(PathWalker, "TestFirstTerrain");
        int testRemainingTerrain = ComputeBindings.FindKernel(PathWalker, "TestRemainingTerrain");
        int resolve = ComputeBindings.FindKernel(PathWalker, "ResolveSteps");
        PathWalker.GetKernelThreadGroupSizes(resolve, out uint pathsPerGroup, out _, out _);

        // Each matched path reserves two sockets. A cell has at most six.
        int maxMatchedPaths = checked(3 * numCellsPerAxis * numCellsPerAxis * numCellsPerAxis);
        const int terrainArgsWordOffset = 3;
        for (int round = 0; round < offsets.WalkRoundCount; round++) {
            int pathCounter = round == 0 ? offsets.anchorPathCounter : offsets.stepQueueCounter + round - 1;
            int fallbackCounter = offsets.stepFallbackCounter + round;
            gpuContext.SetInt(PathWalker, "walkRound", round);
            gpuContext.SetInt(PathWalker, "bCOUNT_stepFallbacks", fallbackCounter);
            for (int pathStart = 0; pathStart < maxMatchedPaths; pathStart += offsets.stepPathsPerBatch) {
                if (pathStart != 0)
                    gpuContext.Work.ClearRange(scratch, 1, fallbackCounter);
                gpuContext.SetInt(PathWalker, "stepPathStart", pathStart);

                ComputeBuffer args = gpuContext.Args.CountToArgs((int)pathsPerGroup, scratch, pathCounter,
                    pathStart, offsets.stepPathsPerBatch);
                gpuContext.DispatchIndirect(PathWalker, propose, args);
                gpuContext.DispatchIndirect(PathWalker, testFirstTerrain, args);
                gpuContext.Args.CountToArgs(1, scratch, fallbackCounter, argsWordOffset: terrainArgsWordOffset);
                gpuContext.DispatchIndirect(PathWalker, testRemainingTerrain, args, terrainArgsWordOffset * sizeof(uint));
                gpuContext.DispatchIndirect(PathWalker, resolve, args);
            }
        }
    }

    private static int BinsPerAxis(int paddedSpan, int binShift) => ((paddedSpan - 1) >> binShift) + 1;

    private static void EmitStructures(int3 planOrigin, int paddedSpan) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.Work.SetSampleData(StructureEmitter, (float3)planOrigin, 1);
        gpuContext.SetInt(StructureEmitter, "numVoxelsPerChunk", paddedSpan);
        gpuContext.SetInt(StructureEmitter, "walkBinsPerAxis", BinsPerAxis(paddedSpan, offsets.walkBinShift));

        // Paths mark connected sockets before anchors queue caps for unused sockets.
        DispatchCounted(StructureEmitter, "EmitPaths", offsets.anchorPathCounter);
        DispatchCounted(StructureEmitter, "EmitAnchors", offsets.anchorDictCounter);
        DispatchCounted(StructureEmitter, "EmitSocketCaps", offsets.socketCapCounter);
    }

    private static void PruneIntersectionsAndEmitFinalStructures(int3 planOrigin, int worldChunkSize) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;

        int numBinsPerAxis = BinsPerAxis(worldChunkSize, offsets.postBinShift);
        gpuContext.SetInt(StructurePostProcess, "numVoxelsPerChunk", worldChunkSize);
        gpuContext.SetInt(StructurePostProcess, "numBinsPerAxis", numBinsPerAxis);
        gpuContext.SetInts(StructurePostProcess, "planOrigin", planOrigin.x, planOrigin.y, planOrigin.z);
        gpuContext.SetBool(StructurePostProcess, "transcribeJigsawWinners", GPUStructureManager.TranscribesJigsawWinners);

        ComputeBuffer scratch = gpuContext.Work.Scratch;
        gpuContext.Work.ClearRange(scratch, numBinsPerAxis * numBinsPerAxis * numBinsPerAxis, offsets.postBinHeadsStart);
        // All three kernels use the same group size and intermediate count.
        int build = ComputeBindings.FindKernel(StructurePostProcess, "BuildStructureBins");
        StructurePostProcess.GetKernelThreadGroupSizes(build, out uint threads, out _, out _);
        ComputeBuffer args = gpuContext.Args.CountToArgs((int)threads, scratch, offsets.intermediateStructCounter);
        gpuContext.DispatchIndirect(StructurePostProcess, build, args);
        gpuContext.DispatchIndirect(StructurePostProcess, ComputeBindings.FindKernel(StructurePostProcess, "CalculateMinDepths"), args);
        gpuContext.DispatchIndirect(StructurePostProcess, ComputeBindings.FindKernel(StructurePostProcess, "EmitFinalStructures"), args);
    }

    private static void DispatchCounted(ComputeShader shader, string kernelName, int counter) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        int kernel = ComputeBindings.FindKernel(shader, kernelName);
        shader.GetKernelThreadGroupSizes(kernel, out uint threads, out _, out _);
        ComputeBuffer args = gpuContext.Args.CountToArgs((int)threads, gpuContext.Work.Scratch, counter);
        gpuContext.DispatchIndirect(shader, kernel, args);
    }

    public struct SSystemOffsets : BufferOffsets {
        public int anchorDictCounter, anchorPathCounter, intermediateStructCounter;
        public int finalStructsCounter, socketCapCounter;
        public int2 countersRange;
        public int structureCapacity, capCapacity;
        public int anchorConnectionStart, anchorsStart, anchorDictStart;
        public int anchorSamplesPerCell, anchorColorCounterStart, anchorCandidatesStart;
        public int anchorWinnersStart, anchorColorListsStart, anchorColorCapacity;
        public int anchorPathStart, socketCapStart, postBinHeadsStart, postBinLinksStart, postBinShift;
        public int intermediateStructStart, finalStructsStart;
        public int stepQueueCounter, stepFallbackCounter, stepFallbacksStart;
        public int stepRoutesStart, stepTerrainStart, stepStatesStart, stepCandidatesStart, stepPathsPerBatch;
        public int walkBinHeadsStart, walkBinNodesStart, walkStepNodeBase, walkBinShift;
        public int2 stepQueuesStart;
        public int graphChoices, graphHeadsStart, graphStatesStart, graphTipsStart;
        public int graphPairsStart, graphEdgesStart, graphLinksStart;
        internal int cacheSocketPathsStart;
        internal int cachedWalkCounter, cachedWalkNodeBase, cachedWalkCapacity, cacheFinalOwnersStart;
        internal int cacheWalkSourceCounter, cacheWalkSourcesStart;

        public int bufferStart { get; }
        public int bufferEnd { get; }
        public int WalkRoundCount { get; }

        public SSystemOffsets(int maxChunkAxis, int connectionDistance, int bufferStart,
            int maxCellsPerChunkAxis, int scratchWords, int candidatesPerTip, int samplesPerCell,
            int walkBinShift, int postBinShift, int walkRounds) {
            this.bufferStart = bufferStart;
            this.walkBinShift = walkBinShift;
            this.postBinShift = postBinShift;
            WalkRoundCount = math.max(1, walkRounds);
            checked {
                int maxCells = maxCellsPerChunkAxis * maxCellsPerChunkAxis * maxCellsPerChunkAxis;
                int maxPaths = maxCells * 6;
                int maxWalkPaths = maxPaths / 2;
                int paddedSpan = maxChunkAxis + 4 * connectionDistance;
                structureCapacity = maxPaths * AVG_STRUCTS_PER_PATH;
                capCapacity = maxPaths;

                int word = bufferStart;
                anchorDictCounter = word++;
                anchorPathCounter = word++;
                intermediateStructCounter = word++;
                finalStructsCounter = word++;
                socketCapCounter = word++;
                cachedWalkCounter = word++;
                cacheWalkSourceCounter = word++;
                anchorColorCounterStart = Allocate(ref word, ANCHOR_COLORS, 1);
                stepQueueCounter = Allocate(ref word, WalkRoundCount - 1, 1);
                stepFallbackCounter = Allocate(ref word, WalkRoundCount, 1);
                anchorConnectionStart = Allocate(ref word, maxCells, 1);
                cacheSocketPathsStart = Allocate(ref word, maxPaths, 1);
                countersRange = new int2(bufferStart, word);

                anchorsStart = Allocate(ref word, maxCells, ANCHOR_WORDS);
                anchorDictStart = Allocate(ref word, maxCells, 1);
                anchorPathStart = Allocate(ref word, maxPaths, 3);
                socketCapStart = Allocate(ref word, capCapacity, SOCKET_CAP_WORDS);
                cacheFinalOwnersStart = Allocate(ref word, structureCapacity, 1);

                int transientStart = word;
                intermediateStructStart = Allocate(ref word, structureCapacity, Creator.STRUCTURE_STRIDE_WORD + 1);
                finalStructsStart = Allocate(ref word, structureCapacity, Creator.STRUCTURE_STRIDE_WORD);
                if (word > scratchWords)
                    throw new InvalidOperationException("Jigsaw structure planning exceeds generation scratch capacity.");

                // Walking's routes and queues expire before emission. Its saved moves
                // live through EmitPaths, where each path also initializes its cull depth.
                int terrainWords = transientStart;
                stepTerrainStart = Allocate(ref terrainWords, maxWalkPaths, TERRAIN_WORDS_PER_PATH);
                int firstQueue = Allocate(ref terrainWords, maxWalkPaths, 1);
                int secondQueue = Allocate(ref terrainWords, maxWalkPaths, 1);
                stepQueuesStart = new int2(firstQueue, secondQueue);
                stepFallbacksStart = Allocate(ref terrainWords, maxWalkPaths, 1);
                stepRoutesStart = Allocate(ref terrainWords, maxWalkPaths, ROUTE_WORDS_PER_PATH);
                int finalStartWord = finalStructsStart * Creator.STRUCTURE_STRIDE_WORD;
                if (terrainWords > finalStartWord)
                    throw new InvalidOperationException("Jigsaw path queues and routes exceed their scratch region.");

                // After EmitPaths, culling uses the final output region for one link per
                // intermediate piece and the bin heads. Final emission overwrites both.
                postBinLinksStart = finalStartWord;
                postBinHeadsStart = postBinLinksStart + structureCapacity;
                int postBinsPerAxis = BinsPerAxis(paddedSpan, postBinShift);
                if (postBinHeadsStart + postBinsPerAxis * postBinsPerAxis * postBinsPerAxis > word)
                    throw new InvalidOperationException("Jigsaw culling bins exceed the final structure region.");

                int candidateWords = finalStartWord;
                stepStatesStart = Allocate(ref candidateWords, maxWalkPaths, 2 + WalkRoundCount);

                // Walking keeps one node per anchor and per accepted path step.
                int walkBinsPerAxis = BinsPerAxis(paddedSpan, walkBinShift);
                walkBinHeadsStart = Allocate(ref candidateWords, walkBinsPerAxis * walkBinsPerAxis * walkBinsPerAxis, 1);
                walkStepNodeBase = maxCells;
                cachedWalkNodeBase = maxCells + maxWalkPaths * WalkRoundCount;
                cacheWalkSourcesStart = Allocate(ref candidateWords, maxWalkPaths * WalkRoundCount, 1);
                int wordsPerPath = 2 * candidatesPerTip * CANDIDATE_WORDS;
                int availableCacheWords = scratchWords - candidateWords - cachedWalkNodeBase * WALK_BIN_NODE_WORDS
                    - wordsPerPath - WALK_BIN_NODE_WORDS - CANDIDATE_WORDS;
                cachedWalkCapacity = math.min(GPUStructureManager.MaxCachedWalkPlacements(maxCells, WalkRoundCount),
                    math.max(0, availableCacheWords / WALK_BIN_NODE_WORDS));
                walkBinNodesStart = Allocate(ref candidateWords, cachedWalkNodeBase + cachedWalkCapacity, WALK_BIN_NODE_WORDS);
                stepCandidatesStart = Allocate(ref candidateWords, 0, CANDIDATE_WORDS);
                if (candidateWords > scratchWords)
                    throw new InvalidOperationException("Jigsaw walk bins exceed generation scratch capacity.");

                // Reserve a bounded slice for each tip so proposals avoid a shared
                // append counter. Batches reuse the candidate slices.
                int pathsThatFit = wordsPerPath == 0 ? maxWalkPaths : (scratchWords - candidateWords) / wordsPerPath;
                stepPathsPerBatch = math.min(math.min(maxWalkPaths, MAX_FALLBACK_GROUPS), pathsThatFit);
                if (stepPathsPerBatch == 0)
                    throw new InvalidOperationException("The jigsaw candidates for one path exceed generation scratch capacity.");

                // Sampling and matching both finish before walking. Only the final
                // anchors and anchor dictionary live beyond the sampling workspace.
                int samplingWord = transientStart;
                anchorWinnersStart = Allocate(ref samplingWord, maxCells, 1);
                Allocate(ref samplingWord, 0, ANCHOR_WORDS);
                int colorCells = AnchorCellsPerColor(maxCellsPerChunkAxis);
                int wordsPerSample = maxCells * ANCHOR_WORDS + ANCHOR_COLORS * colorCells;
                // Match the 29-bit candidate index in SampleAnchors.compute.
                if (samplesPerCell > math.min((scratchWords - samplingWord) / wordsPerSample, (1 << 29) / maxCells))
                    throw new InvalidOperationException("Jigsaw anchor sampling exceeds scratch capacity. Reduce Anchor Samples Per Cell.");

                anchorSamplesPerCell = samplesPerCell;
                anchorColorCapacity = colorCells * samplesPerCell;
                anchorCandidatesStart = Allocate(ref samplingWord, maxCells * samplesPerCell, ANCHOR_WORDS);
                anchorColorListsStart = Allocate(ref samplingWord, ANCHOR_COLORS * anchorColorCapacity, 1);

                // One edge slot stores a two-word nomination/worklist entry, a
                // three-word edge, and one link per endpoint. Allow two words
                // of alignment padding for the three-word edge records.
                int graphWord = transientStart;
                int maxSockets = maxCells * 6;
                graphTipsStart = Allocate(ref graphWord, maxSockets, 4);
                graphHeadsStart = Allocate(ref graphWord, maxSockets, 1);
                graphStatesStart = Allocate(ref graphWord, maxSockets, 1);
                graphChoices = math.min(MAX_GRAPH_CHOICES, (scratchWords - graphWord - 2) / (maxSockets * 7));
                if (graphChoices < 1)
                    throw new InvalidOperationException("Jigsaw socket matching exceeds generation scratch capacity.");
                int graphEdgeCapacity = maxSockets * graphChoices;
                graphPairsStart = Allocate(ref graphWord, graphEdgeCapacity, 2);
                graphEdgesStart = Allocate(ref graphWord, graphEdgeCapacity, 3);
                graphLinksStart = Allocate(ref graphWord, graphEdgeCapacity * 2, 1);

                bufferEnd = math.max(math.max(samplingWord, graphWord),
                    math.max(word, candidateWords + stepPathsPerBatch * wordsPerPath));
            }
        }

        // Typed bindings address elements of different strides in the same word buffer.
        private static int Allocate(ref int word, int count, int stride) {
            int start = checked((word + stride - 1) / stride);
            word = checked((start + count) * stride);
            return start;
        }
    }
}
}
