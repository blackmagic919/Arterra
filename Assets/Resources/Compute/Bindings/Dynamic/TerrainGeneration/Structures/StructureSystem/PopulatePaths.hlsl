#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/PopulatePaths.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_POPULATEPATHS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_POPULATEPATHS_DYNAMIC

StructuredBuffer<uint2> batchRanges;
StructuredBuffer<int> batchPathList;
StructuredBuffer<pathEnds> endPoints;
StructuredBuffer<anchor> anchors;
StructuredBuffer<uint3> anchorPaths;
RWStructuredBuffer<PathNode> batchVisit;
RWStructuredBuffer<uint2> pathMeet;
RWStructuredBuffer<uint> frontierBuffer;
StructuredBuffer<uint3> pathPrefix;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<intermediateStructureData> genStructures;
RWStructuredBuffer<uint> socketUsage;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

void InterlockedMaxBatchVisitVisitedWithOriginal(uint index, uint value, out uint original) {
    InterlockedMax(batchVisit[index].visited, value, original);
}

void InterlockedMaxPathMeetY(uint index, uint value) {
    InterlockedMax(pathMeet[index].y, value);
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

pathEnds LoadEndPoints(uint index) {
    return endPoints[index];
}

uint LoadFrontierBuffer(uint index) {
    return frontierBuffer[index];
}

uint3 LoadPathPrefix(uint index) {
    return pathPrefix[index];
}

uint LoadSocketUsage(uint index) {
    return socketUsage[index];
}

void StoreBatchVisit(uint index, PathNode value) {
    batchVisit[index] = value;
}

void StoreBatchVisitId(uint index, int value) {
    batchVisit[index].id = value;
}

void StoreBatchVisitVisited(uint index, uint value) {
    batchVisit[index].visited = value;
}

void StoreFrontierBuffer(uint index, uint value) {
    frontierBuffer[index] = value;
}

void StoreGenStructures(uint index, intermediateStructureData value) {
    genStructures[index] = value;
}

void StorePathMeet(uint index, uint2 value) {
    pathMeet[index] = value;
}

void StorePathMeetX(uint index, uint value) {
    pathMeet[index].x = value;
}

#endif
