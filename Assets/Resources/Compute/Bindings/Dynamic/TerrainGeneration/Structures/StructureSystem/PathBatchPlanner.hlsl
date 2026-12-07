#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/PathBatchPlanner.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_PATHBATCHPLANNER_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_PATHBATCHPLANNER_DYNAMIC

StructuredBuffer<pathEnds> endPoints;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<uint3> pathPrefix;
RWStructuredBuffer<uint2> batchPrefix;
RWStructuredBuffer<uint2> batchRanges;
RWStructuredBuffer<int> batchPathList;
RWStructuredBuffer<uint2> pathMeet;
RWStructuredBuffer<PathNode> batchVisit;

uint2 LoadBatchPrefix(uint index) {
    return batchPrefix[index];
}

int LoadCounters(uint index) {
    return counters[index];
}

pathEnds LoadEndPoints(uint index) {
    return endPoints[index];
}

uint3 LoadPathPrefix(uint index) {
    return pathPrefix[index];
}

void StoreBatchPathList(uint index, int value) {
    batchPathList[index] = value;
}

void StoreBatchPrefix(uint index, uint2 value) {
    batchPrefix[index] = value;
}

void StoreBatchRanges(uint index, uint2 value) {
    batchRanges[index] = value;
}

void StoreBatchVisit(uint index, PathNode value) {
    batchVisit[index] = value;
}

void StorePathMeet(uint index, uint2 value) {
    pathMeet[index] = value;
}

void StorePathPrefix(uint index, uint3 value) {
    pathPrefix[index] = value;
}

#endif
