#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/StructurePathTypes.hlsl"
#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_DYNAMIC

RWStructuredBuffer<int> anchorDict;
RWStructuredBuffer<anchor> anchors;
RWStructuredBuffer<uint> anchorWords;
RWStructuredBuffer<uint3> anchorPaths;
RWStructuredBuffer<uint2> danglingDepths;
RWStructuredBuffer<uint> anchorConnections;
RWStructuredBuffer<uint3> SocketCaps;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<intermediateStructureData> intermediateStructures;
RWStructuredBuffer<structureData> finalStructures;
RWStructuredBuffer<int> binHeads;
RWStructuredBuffer<BinNode> binList;
RWStructuredBuffer<int> maxDepths;
RWStructuredBuffer<uint> walkQueues;
RWStructuredBuffer<WalkRoute> walkRoutes;
RWStructuredBuffer<WalkTerrainState> walkTerrain;
RWStructuredBuffer<uint> walkStates;
RWStructuredBuffer<WalkCandidate> walkCandidates;
RWStructuredBuffer<WalkBinNode> walkBinNodes;
RWStructuredBuffer<uint> graphWords;
RWStructuredBuffer<uint2> graphPairs;
RWStructuredBuffer<uint3> graphEdges;
RWStructuredBuffer<uint4> graphTips;

uint LoadGraphWord(uint index) { return graphWords[index]; }
void StoreGraphWord(uint index, uint value) { graphWords[index] = value; }

void ExchangeGraphWord(uint index, uint value, out uint previous) {
    InterlockedExchange(graphWords[index], value, previous);
}

void OrGraphWord(uint index, uint value, out uint previous) {
    InterlockedOr(graphWords[index], value, previous);
}

uint2 LoadGraphPair(uint index) { return graphPairs[index]; }
void StoreGraphPair(uint index, uint2 value) { graphPairs[index] = value; }
uint3 LoadGraphEdge(uint index) { return graphEdges[index]; }
void StoreGraphEdge(uint index, uint3 value) { graphEdges[index] = value; }
uint4 LoadGraphTip(uint index) { return graphTips[index]; }
void StoreGraphTip(uint index, uint4 value) { graphTips[index] = value; }

WalkBinNode LoadWalkBinNode(uint index) { return walkBinNodes[index]; }
void StoreWalkBinNode(uint index, WalkBinNode node) { walkBinNodes[index] = node; }

uint LoadAnchorWord(uint index) { return anchorWords[index]; }
void StoreAnchorWord(uint index, uint value) { anchorWords[index] = value; }

void InterlockedMaxAnchorWord(uint index, uint value) {
    InterlockedMax(anchorWords[index], value);
}

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

void InterlockedOrAnchorConnections(uint index, uint value) {
    InterlockedOr(anchorConnections[index], value);
}

uint LoadAnchorConnections(uint index) {
    return anchorConnections[index];
}

int LoadAnchorDict(uint index) {
    return anchorDict[index];
}

uint3 LoadAnchorPaths(uint index) {
    return anchorPaths[index];
}

anchor LoadAnchors(uint index) {
    return anchors[index];
}

int LoadCounters(uint index) {
    return counters[index];
}

void StoreAnchorDict(uint index, int value) {
    anchorDict[index] = value;
}

void StoreAnchors(uint index, anchor value) {
    anchors[index] = value;
}

void StoreAnchorPaths(uint index, uint3 value) {
    anchorPaths[index] = value;
}

void StoreIntermediateStructure(uint index, intermediateStructureData value) {
    intermediateStructures[index] = value;
}

void StoreSocketCaps(uint index, uint3 value) {
    SocketCaps[index] = value;
}

void CompareExchangeCounters(uint index, int expected, int value, out int previous) {
    InterlockedCompareExchange(counters[index], expected, value, previous);
}

uint3 LoadSocketCaps(uint index) {
    return SocketCaps[index];
}

void StoreDanglingDepths(uint index, uint2 value) {
    danglingDepths[index] = value;
}

void InterlockedCompareExchangeBinHeadsWithOriginal(uint index, int compareValue, int value, out int original) {
    InterlockedCompareExchange(binHeads[index], compareValue, value, original);
}

void InterlockedMinDanglingDepthsX(uint index, uint value) {
    InterlockedMin(danglingDepths[index].x, value);
}

void InterlockedMinMaxDepths(uint index, int value) {
    InterlockedMin(maxDepths[index], value);
}

int LoadBinHeads(uint index) {
    return binHeads[index];
}

BinNode LoadBinList(uint index) {
    return binList[index];
}

uint2 LoadDanglingDepths(uint index) {
    return danglingDepths[index];
}

intermediateStructureData LoadIntermediateStructures(uint index) {
    return intermediateStructures[index];
}

int LoadMaxDepths(uint index) {
    return maxDepths[index];
}

void StoreBinHeads(uint index, int value) {
    binHeads[index] = value;
}

void StoreBinListPrev(uint index, int value) {
    binList[index].prev = value;
}

void StoreBinListStructIndex(uint index, int value) {
    binList[index].structIndex = value;
}

void StoreCounters(uint index, int value) {
    counters[index] = value;
}

void StoreFinalStructures(uint index, structureData value) {
    finalStructures[index] = value;
}

void StoreMaxDepths(uint index, int value) {
    maxDepths[index] = value;
}

uint LoadWalkQueue(uint index) {
    return walkQueues[index];
}

void StoreWalkQueue(uint index, uint path) {
    walkQueues[index] = path;
}

WalkRoute LoadWalkRoute(uint index) {
    return walkRoutes[index];
}

void StoreWalkRoute(uint index, WalkRoute route) {
    walkRoutes[index] = route;
}

int3 LoadRouteTipPosition(uint index, bool endTip) {
    return endTip ? walkRoutes[index].end.position : walkRoutes[index].start.position;
}

void StoreRouteTip(uint index, bool endTip, WalkTip tip) {
    if (endTip)
        walkRoutes[index].end = tip;
    else
        walkRoutes[index].start = tip;
}

uint LoadWalkWinner(uint index) {
    return walkTerrain[index].winner;
}

WalkTerrainState LoadWalkTerrain(uint index) {
    return walkTerrain[index];
}

void StoreTipCandidates(uint index, uint tipOrder, uint candidate, uint count) {
    if (tipOrder == 0u) {
        walkTerrain[index].firstTipCandidate = candidate;
        walkTerrain[index].firstTipCount = count;
    } else {
        walkTerrain[index].secondTipCandidate = candidate;
        walkTerrain[index].secondTipCount = count;
    }
}

void StoreFirstTerrainResult(uint index, uint first, uint winner) {
    walkTerrain[index].first = first;
    walkTerrain[index].winner = winner;
}

void CompareExchangeWalkWinner(uint index, uint expected, uint candidate, out uint previous) {
    InterlockedCompareExchange(walkTerrain[index].winner, expected, candidate, previous);
}

WalkState LoadWalkState(uint index) {
    uint word = WalkStateWord(index);
    WalkState state;
    state.steps = walkStates[word];
    state.connected = walkStates[word + 1u];
    return state;
}

void StoreWalkState(uint index, WalkState state) {
    uint word = WalkStateWord(index);
    walkStates[word] = state.steps;
    walkStates[word + 1u] = state.connected;
}

uint LoadWalkMove(uint index, uint step) {
    return walkStates[WalkStateWord(index) + 2u + step];
}

void StoreWalkMove(uint index, uint step, uint token) {
    walkStates[WalkStateWord(index) + 2u + step] = token;
}

WalkCandidate LoadWalkCandidate(uint index) {
    return walkCandidates[index];
}

void StoreWalkCandidate(uint index, WalkCandidate candidate) {
    walkCandidates[index] = candidate;
}

#endif
