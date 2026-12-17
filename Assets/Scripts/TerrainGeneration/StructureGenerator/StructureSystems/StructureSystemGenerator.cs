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
    // A socket owns one word with a four-bit inbox for each of its nominated edges.
    private const int MAX_GRAPH_CHOICES = 8;

    private static int AnchorGridOffset => -2 * jigsaw.MaxConnectionDist;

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
        int walkBinHalfExtent = StructSystem.MaxStructureSpan / 2;
        int walkBinSize = Mathf.NextPowerOfTwo(math.max(jigsaw.StructureColoringBinSize, walkBinHalfExtent));
        int walkBinShift = math.tzcnt((uint)walkBinSize);
        offsets = new SSystemOffsets(maxChunkSize, jigsaw.MaxConnectionDist, jigsaw.StructureColoringBinSize, 0,
            AnchorAxisCapacity(maxChunkSize, rSettings.mapChunkSize), gpuContext.Work.Scratch.count,
            StructSystem.MaxStepCandidatesPerTip, math.max(1, jigsaw.AnchorSamplesPerCell), walkBinShift, jigsaw.WalkRounds);

        void BindScratch(ComputeShader shader, string kernelName, params string[] typedBindings) {
            int kernel = ComputeBindings.FindKernel(shader, kernelName);
            ComputeBindings.BindShared(gpuContext, shader, kernel, gpuContext.Work.Scratch, typedBindings);
        }

        BindScratch(AnchorSampler, "SamplePoints", "anchors");
        BindScratch(AnchorSampler, "AnalyzeAnchorCandidates", "counters", "anchors", "anchorWords");
        BindScratch(AnchorSampler, "ElectAnchors", "counters", "anchors", "anchorWords");
        BindScratch(AnchorSampler, "WriteAnchors", "counters", "anchors", "anchorWords", "anchorDict");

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
        BindScratch(GraphConnector, "ProposeSocketEdges", "counters", "anchorDict", "anchors", "graphTips", "graphPairs");
        BindScratch(GraphConnector, "BuildSocketEdges", "counters", "anchorDict", "graphPairs", "graphEdges", "graphWords");
        BindScratch(GraphConnector, "SortSocketEdges", "counters", "anchorDict", "graphEdges", "graphWords");
        BindScratch(GraphConnector, "ResolveSocketEdges",
            "counters", "anchorDict", "graphPairs", "graphEdges", "graphWords", "anchorPaths");

        gpuContext.SetInt(GraphConnector, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(GraphConnector, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(GraphConnector, "cellSize", jigsaw.CellSize);
        gpuContext.SetInt(GraphConnector, "neighborCellRadius", (jigsaw.MaxConnectionDist + jigsaw.CellSize - 1) / jigsaw.CellSize);
        gpuContext.SetInt(GraphConnector, "reachabilityRadius", jigsaw.MaxConnectionDist);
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

        BindScratch(PathWalker, "BinWalkAnchors", "counters", "anchorDict", "anchors", "graphWords", "walkBinNodes");
        BindScratch(PathWalker, "ProposeSteps",
            "counters", "anchorPaths", "anchors", "walkQueues", "walkRoutes", "walkTerrain", "walkStates", "walkCandidates");
        BindScratch(PathWalker, "TestFirstTerrain",
            "counters", "walkQueues", "walkRoutes", "walkTerrain", "walkCandidates", "graphWords", "walkBinNodes");
        BindScratch(PathWalker, "TestRemainingTerrain",
            "walkQueues", "walkRoutes", "walkTerrain", "walkCandidates", "graphWords", "walkBinNodes");
        BindScratch(PathWalker, "ResolveSteps",
            "counters", "walkQueues", "walkRoutes", "walkTerrain", "walkStates", "walkCandidates", "graphWords", "walkBinNodes");

        gpuContext.SetInt(PathWalker, "bCOUNT_paths", offsets.anchorPathCounter);
        gpuContext.SetInt(PathWalker, "walkRoundCount", offsets.WalkRoundCount);
        gpuContext.SetInt(PathWalker, "bCOUNT_dict", offsets.anchorDictCounter);
        gpuContext.SetInt(PathWalker, "bSTART_dict", offsets.anchorDictStart);
        gpuContext.SetInt(PathWalker, "bSTART_paths", offsets.anchorPathStart);
        gpuContext.SetInt(PathWalker, "bSTART_anchors", offsets.anchorsStart);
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
        gpuContext.SetInt(PathWalker, "bSTART_walkBinHeads", offsets.walkBinHeadsStart);
        gpuContext.SetInt(PathWalker, "bSTART_walkBinNodes", offsets.walkBinNodesStart);
        gpuContext.SetInt(PathWalker, "walkStepNodeBase", offsets.walkStepNodeBase);
        gpuContext.SetInt(PathWalker, "walkBinHalfExtent", walkBinHalfExtent);
        gpuContext.SetInt(PathWalker, "walkBinShift", offsets.walkBinShift);
        gpuContext.SetInt(PathWalker, "oCellOffset", originOffset);
        structureCreator.SetStructIDSettings(PathWalker);

        BindScratch(StructureEmitter, "EmitPaths",
            "counters", "anchorPaths", "anchors", "anchorConnections", "SocketCaps", "intermediateStructures", "walkStates");
        BindScratch(StructureEmitter, "EmitAnchors",
            "counters", "anchorDict", "anchors", "anchorConnections", "SocketCaps", "intermediateStructures");
        BindScratch(StructureEmitter, "EmitSocketCaps",
            "counters", "SocketCaps", "intermediateStructures", "danglingDepths");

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
        gpuContext.SetInt(StructureEmitter, "bSTART_danglingDepths", offsets.danglingDepthsStart);
        gpuContext.SetInt(StructureEmitter, "capCapacity", offsets.capCapacity);
        structureCreator.SetStructIDSettings(StructureEmitter);

        BindScratch(StructurePostProcess, "InitStructurePruneState", "counters", "binHeads");
        BindScratch(StructurePostProcess, "InitDepthTables", "counters", "maxDepths");
        BindScratch(StructurePostProcess, "BuildStructureBins",
            "counters", "intermediateStructures", "binHeads", "binList");
        BindScratch(StructurePostProcess, "CalculateMinDepths",
            "counters", "intermediateStructures", "binHeads", "binList", "maxDepths", "danglingDepths");
        BindScratch(StructurePostProcess, "EmitFinalStructures",
            "counters", "intermediateStructures", "finalStructures", "maxDepths", "danglingDepths");

        gpuContext.SetInt(StructurePostProcess, "bCOUNT_final", offsets.finalStructsCounter);
        gpuContext.SetInt(StructurePostProcess, "bCOUNT_binList", offsets.binListCounter);
        gpuContext.SetInt(StructurePostProcess, "bSTART_binHeads", offsets.binHeadsStart);
        gpuContext.SetInt(StructurePostProcess, "binSize", jigsaw.StructureColoringBinSize);
        gpuContext.SetInt(StructurePostProcess, "bCOUNT_paths", offsets.anchorPathCounter);
        gpuContext.SetInt(StructurePostProcess, "bSTART_capCounts", offsets.socketCapCounter);
        gpuContext.SetInt(StructurePostProcess, "capCapacity", offsets.capCapacity);
        gpuContext.SetInt(StructurePostProcess, "bSTART_maxDepths", offsets.maxDepthsStart);
        gpuContext.SetInt(StructurePostProcess, "bSTART_danglingDepths", offsets.danglingDepthsStart);
        gpuContext.SetInt(StructurePostProcess, "bCOUNT_intermediate", offsets.intermediateStructCounter);
        gpuContext.SetInt(StructurePostProcess, "bSTART_intermediate", offsets.intermediateStructStart);
        gpuContext.SetInt(StructurePostProcess, "bSTART_binList", offsets.binListStart);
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

        SampleSystemAnchors(planOrigin, firstAnchorCell, numCellsPerAxis);
        ConnectGraphAnchors(firstAnchorGridPosition, numCellsPerAxis);
        WalkPaths(planOrigin, paddedSpan, numCellsPerAxis);
        EmitStructures(planOrigin, paddedSpan);
        PruneIntersectionsAndEmitFinalStructures(planOrigin, paddedSpan);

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

        int write = ComputeBindings.FindKernel(AnchorSampler, "WriteAnchors");
        gpuContext.SetInt(AnchorSampler, "anchorCellCount", cellCount);
        gpuContext.Dispatch(AnchorSampler, write, AnchorDispatchGroups(write, cellCount), 1, 1);
    }

    private static int AnchorDispatchGroups(int kernel, int itemCount) {
        AnchorSampler.GetKernelThreadGroupSizes(kernel, out uint threads, out _, out _);
        return (itemCount + (int)threads - 1) / (int)threads;
    }

    private static void ConnectGraphAnchors(int3 firstAnchorGridPosition, int numCellsPerAxis) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.SetInts(GraphConnector, "firstAnchorGridPosition",
            firstAnchorGridPosition.x, firstAnchorGridPosition.y, firstAnchorGridPosition.z);
        gpuContext.SetInt(GraphConnector, "numPointsPerAxis", numCellsPerAxis);

        DispatchCounted(GraphConnector, "PrepareSocketTips", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "ProposeSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "BuildSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "SortSocketEdges", offsets.anchorDictCounter);
        DispatchCounted(GraphConnector, "ResolveSocketEdges", offsets.anchorDictCounter);
    }

    private static void WalkPaths(int3 planOrigin, int paddedSpan, int numCellsPerAxis) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.Work.SetSampleData(PathWalker, (float3)planOrigin, 1);

        int binsPerAxis = WalkBinsPerAxis(paddedSpan, offsets.walkBinShift);
        gpuContext.SetInt(PathWalker, "walkBinsPerAxis", binsPerAxis);
        ComputeBuffer scratch = gpuContext.Work.Scratch;
        gpuContext.Work.ClearRange(scratch, checked(binsPerAxis * binsPerAxis * binsPerAxis), offsets.walkBinHeadsStart);
        DispatchCounted(PathWalker, "BinWalkAnchors", offsets.anchorDictCounter);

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

    private static int WalkBinsPerAxis(int paddedSpan, int binShift) => ((paddedSpan - 1) >> binShift) + 1;

    private static void EmitStructures(int3 planOrigin, int paddedSpan) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        gpuContext.Work.SetSampleData(StructureEmitter, (float3)planOrigin, 1);
        gpuContext.SetInt(StructureEmitter, "numVoxelsPerChunk", paddedSpan);

        // Paths mark connected sockets before anchors queue caps for unused sockets.
        DispatchCounted(StructureEmitter, "EmitPaths", offsets.anchorPathCounter);
        DispatchCounted(StructureEmitter, "EmitAnchors", offsets.anchorDictCounter);
        DispatchCounted(StructureEmitter, "EmitSocketCaps", offsets.socketCapCounter);
    }

    private static void PruneIntersectionsAndEmitFinalStructures(int3 planOrigin, int worldChunkSize) {
        GraphicsResourceContext gpuContext = GraphicsGeneration;

        int binSize = jigsaw.StructureColoringBinSize;
        int numBinsPerAxis = Mathf.CeilToInt(worldChunkSize / (float)binSize);
        gpuContext.SetInt(StructurePostProcess, "numVoxelsPerChunk", worldChunkSize);
        gpuContext.SetInt(StructurePostProcess, "numBinsPerAxis", numBinsPerAxis);
        gpuContext.SetInt(StructurePostProcess, "binListCapacity", offsets.structureCapacity);
        gpuContext.SetInts(StructurePostProcess, "planOrigin", planOrigin.x, planOrigin.y, planOrigin.z);

        int kernel = ComputeBindings.FindKernel(StructurePostProcess, "InitStructurePruneState");
        StructurePostProcess.GetKernelThreadGroupSizes(kernel, out uint binThreads, out uint _, out _);
        int binGroupsPerAxis = Mathf.CeilToInt(numBinsPerAxis / (float)binThreads);
        gpuContext.Dispatch(StructurePostProcess, kernel, binGroupsPerAxis, binGroupsPerAxis, binGroupsPerAxis);

        DispatchCounted(StructurePostProcess, "InitDepthTables", offsets.anchorPathCounter);
        DispatchCounted(StructurePostProcess, "BuildStructureBins", offsets.intermediateStructCounter);
        DispatchCounted(StructurePostProcess, "CalculateMinDepths", offsets.intermediateStructCounter);
        DispatchCounted(StructurePostProcess, "EmitFinalStructures", offsets.intermediateStructCounter);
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
        public int finalStructsCounter, socketCapCounter, binListCounter;
        public int2 countersRange;
        public int structureCapacity, capCapacity;
        public int anchorConnectionStart, anchorsStart, anchorDictStart;
        public int anchorSamplesPerCell, anchorColorCounterStart, anchorCandidatesStart;
        public int anchorWinnersStart, anchorColorListsStart, anchorColorCapacity;
        public int anchorPathStart, socketCapStart, binHeadsStart, binListStart;
        public int intermediateStructStart, maxDepthsStart, danglingDepthsStart, finalStructsStart;
        public int stepQueueCounter, stepFallbackCounter, stepFallbacksStart;
        public int stepRoutesStart, stepTerrainStart, stepStatesStart, stepCandidatesStart, stepPathsPerBatch;
        public int walkBinHeadsStart, walkBinNodesStart, walkStepNodeBase, walkBinShift;
        public int2 stepQueuesStart;
        public int graphChoices, graphHeadsStart, graphStatesStart, graphTipsStart;
        public int graphPairsStart, graphEdgesStart, graphLinksStart;

        public int bufferStart { get; }
        public int bufferEnd { get; }
        public int WalkRoundCount { get; }

        public SSystemOffsets(int maxChunkAxis, int connectionDistance, int binSize, int bufferStart,
            int maxCellsPerChunkAxis, int scratchWords, int candidatesPerTip, int samplesPerCell, int walkBinShift, int walkRounds) {
            this.bufferStart = bufferStart;
            this.walkBinShift = walkBinShift;
            WalkRoundCount = math.max(1, walkRounds);
            checked {
                int maxCells = maxCellsPerChunkAxis * maxCellsPerChunkAxis * maxCellsPerChunkAxis;
                int maxPaths = maxCells * 6;
                int maxWalkPaths = maxPaths / 2;
                int maxBinsPerAxis = (maxChunkAxis + 4 * connectionDistance + binSize - 1) / binSize;
                int maxBins = maxBinsPerAxis * maxBinsPerAxis * maxBinsPerAxis;
                structureCapacity = maxPaths * AVG_STRUCTS_PER_PATH;
                capCapacity = maxPaths;

                int word = bufferStart;
                anchorDictCounter = word++;
                anchorPathCounter = word++;
                intermediateStructCounter = word++;
                finalStructsCounter = word++;
                socketCapCounter = word++;
                binListCounter = word++;
                anchorColorCounterStart = Allocate(ref word, ANCHOR_COLORS, 1);
                stepQueueCounter = Allocate(ref word, WalkRoundCount - 1, 1);
                stepFallbackCounter = Allocate(ref word, WalkRoundCount, 1);
                anchorConnectionStart = Allocate(ref word, maxCells, 1);
                countersRange = new int2(bufferStart, word);

                anchorsStart = Allocate(ref word, maxCells, ANCHOR_WORDS);
                anchorDictStart = Allocate(ref word, maxCells, 1);
                anchorPathStart = Allocate(ref word, maxPaths, 3);
                socketCapStart = Allocate(ref word, capCapacity, 3);

                // Walking uses the bin region first, with wider records than bin heads.
                Allocate(ref word, 0, TERRAIN_WORDS_PER_PATH);
                binHeadsStart = Allocate(ref word, maxBins, 1);
                binListStart = Allocate(ref word, structureCapacity, 2);
                intermediateStructStart = Allocate(ref word, structureCapacity, 6);
                maxDepthsStart = Allocate(ref word, maxPaths, 1);
                danglingDepthsStart = Allocate(ref word, capCapacity, 2);
                finalStructsStart = Allocate(ref word, structureCapacity, Creator.STRUCTURE_STRIDE_WORD);
                if (word > scratchWords)
                    throw new InvalidOperationException("Jigsaw structure planning exceeds generation scratch capacity.");

                // The bins are built after walking. Route state expires before the path writer
                // uses the intermediate structures, while the saved moves live through writing.
                int terrainWords = binHeadsStart;
                stepTerrainStart = Allocate(ref terrainWords, maxWalkPaths, TERRAIN_WORDS_PER_PATH);
                int firstQueue = Allocate(ref terrainWords, maxWalkPaths, 1);
                int secondQueue = Allocate(ref terrainWords, maxWalkPaths, 1);
                stepQueuesStart = new int2(firstQueue, secondQueue);
                stepFallbacksStart = Allocate(ref terrainWords, maxWalkPaths, 1);
                int routeWords = intermediateStructStart * 6;
                stepRoutesStart = Allocate(ref routeWords, maxWalkPaths, ROUTE_WORDS_PER_PATH);
                int candidateWords = maxDepthsStart;
                stepStatesStart = Allocate(ref candidateWords, maxWalkPaths, 2 + WalkRoundCount);
                if (terrainWords > intermediateStructStart * 6 ||
                    routeWords > maxDepthsStart ||
                    candidateWords > word)
                    throw new InvalidOperationException("Jigsaw path walking exceeds its scratch regions.");

                // Walking keeps one node per anchor and per accepted path step. The
                // post-process bins overlap live walk state, so these bins use their own range.
                int walkBinsPerAxis = WalkBinsPerAxis(maxChunkAxis + 4 * connectionDistance, walkBinShift);
                walkBinHeadsStart = Allocate(ref candidateWords, walkBinsPerAxis * walkBinsPerAxis * walkBinsPerAxis, 1);
                walkStepNodeBase = maxCells;
                walkBinNodesStart = Allocate(ref candidateWords, maxCells + maxWalkPaths * WalkRoundCount, WALK_BIN_NODE_WORDS);
                stepCandidatesStart = Allocate(ref candidateWords, 0, CANDIDATE_WORDS);
                if (candidateWords > scratchWords)
                    throw new InvalidOperationException("Jigsaw walk bins exceed generation scratch capacity.");

                // Reserve a bounded slice for each tip so proposals avoid a shared
                // append counter. Batches reuse the candidate slices.
                int wordsPerPath = 2 * candidatesPerTip * CANDIDATE_WORDS;
                int pathsThatFit = wordsPerPath == 0 ? maxWalkPaths : (scratchWords - candidateWords) / wordsPerPath;
                stepPathsPerBatch = math.min(math.min(maxWalkPaths, MAX_FALLBACK_GROUPS), pathsThatFit);
                if (stepPathsPerBatch == 0)
                    throw new InvalidOperationException("The jigsaw candidates for one path exceed generation scratch capacity.");

                // Sampling and matching both finish before walking. Only the final
                // anchors and anchor dictionary live beyond the sampling workspace.
                int samplingWord = binHeadsStart;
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
                int graphWord = binHeadsStart;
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
