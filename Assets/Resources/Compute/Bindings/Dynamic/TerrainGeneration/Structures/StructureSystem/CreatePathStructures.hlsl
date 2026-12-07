#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/CreatePathStructures.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_CREATEPATHSTRUCTURES_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_CREATEPATHSTRUCTURES_DYNAMIC

RWStructuredBuffer<PathNode> batchVisit;
StructuredBuffer<pathEnds> endPoints;
StructuredBuffer<uint2> batchRanges;
StructuredBuffer<int> batchPathList;
StructuredBuffer<uint3> pathPrefix;
RWStructuredBuffer<uint3> SocketCaps;
StructuredBuffer<uint3> anchorPaths;
StructuredBuffer<anchor> anchors;
RWStructuredBuffer<uint2> pathMeet;
RWStructuredBuffer<uint2> danglingDepths;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<intermediateStructureData> genStructures;
RWStructuredBuffer<uint> socketUsage;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

void InterlockedMaxSocketUsageWithOriginal(uint index, uint value, out uint original) {
    InterlockedMax(socketUsage[index], value, original);
}

uint3 LoadAnchorPaths(uint index) {
    return anchorPaths[index];
}

anchor LoadAnchors(uint index) {
    return anchors[index];
}

int LoadBatchPathList(uint index) {
    return batchPathList[index];
}

uint2 LoadBatchRanges(uint index) {
    return batchRanges[index];
}

PathNode LoadBatchVisit(uint index) {
    return batchVisit[index];
}

int LoadCounters(uint index) {
    return counters[index];
}

pathEnds LoadEndPoints(uint index) {
    return endPoints[index];
}

uint2 LoadPathMeet(uint index) {
    return pathMeet[index];
}

uint3 LoadPathPrefix(uint index) {
    return pathPrefix[index];
}

uint3 LoadSocketCaps(uint index) {
    return SocketCaps[index];
}

uint LoadSocketUsage(uint index) {
    return socketUsage[index];
}

void StoreDanglingDepths(uint index, uint2 value) {
    danglingDepths[index] = value;
}

void StoreGenStructures(uint index, intermediateStructureData value) {
    genStructures[index] = value;
}

void StoreSocketCaps(uint index, uint3 value) {
    SocketCaps[index] = value;
}

#endif
