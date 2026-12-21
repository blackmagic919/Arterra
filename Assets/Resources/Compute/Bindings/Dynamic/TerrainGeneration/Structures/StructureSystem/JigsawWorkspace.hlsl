#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/StructurePathTypes.hlsl"
#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_DYNAMIC

RWStructuredBuffer<int> anchorDict;
RWStructuredBuffer<anchor> anchors;
RWStructuredBuffer<uint> anchorWords;
RWStructuredBuffer<uint3> anchorPaths;
RWStructuredBuffer<uint> anchorConnections;
RWStructuredBuffer<SocketCap> SocketCaps;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<intermediateStructureData> intermediateStructures;
RWStructuredBuffer<structureData> finalStructures;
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

void MaxGraphWord(uint index, uint value) { InterlockedMax(graphWords[index], value); }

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

uint2 LoadPathSockets(uint index) {
    return anchorPaths[index].xy;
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

void StorePathSockets(uint index, uint2 sockets) {
    anchorPaths[index] = uint3(sockets, 0u);
}

void StoreIntermediateStructure(uint index, intermediateStructureData value) {
    intermediateStructures[index] = value;
}

void StoreSocketCaps(uint index, SocketCap value) {
    SocketCaps[index] = value;
}

void CompareExchangeCounters(uint index, int expected, int value, out int previous) {
    InterlockedCompareExchange(counters[index], expected, value, previous);
}

SocketCap LoadSocketCaps(uint index) {
    return SocketCaps[index];
}

SocketCapSource LoadSocketCapSource(uint index) {
    return SocketCaps[index].source;
}

// The root port expires when the cap starts emitting.
void StoreCapCullDepth(uint index, uint depth) {
    SocketCaps[index].portOrCullDepth = depth;
}

void CullCapAtDepth(uint index, uint depth) {
    InterlockedMin(SocketCaps[index].portOrCullDepth, depth);
}

uint LoadPathCullDepth(uint index) {
    return anchorPaths[index].z;
}

void StorePathCullDepth(uint index, uint depth) {
    anchorPaths[index].z = depth;
}

void CullPathAtDepth(uint index, uint depth) {
    InterlockedMin(anchorPaths[index].z, depth);
}

intermediateStructureData LoadIntermediateStructures(uint index) {
    return intermediateStructures[index];
}

void StoreCounters(uint index, int value) {
    counters[index] = value;
}

void StoreFinalStructures(uint index, structureData value) {
    finalStructures[index] = value;
}

structureData LoadFinalStructures(uint index) { return finalStructures[index]; }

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
