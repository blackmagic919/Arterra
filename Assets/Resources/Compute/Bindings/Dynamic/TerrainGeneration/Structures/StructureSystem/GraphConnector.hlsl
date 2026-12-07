#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/GraphConnector.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_GRAPHCONNECTOR_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_GRAPHCONNECTOR_DYNAMIC

RWStructuredBuffer<int> counters;
StructuredBuffer<int> anchorDict;
StructuredBuffer<anchor> anchors;
RWStructuredBuffer<uint3> anchorPaths;
RWStructuredBuffer<uint> socketUsage;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

void InterlockedMaxSocketUsageWithOriginal(uint index, uint value, out uint original) {
    InterlockedMax(socketUsage[index], value, original);
}

int LoadAnchorDict(uint index) {
    return anchorDict[index];
}

anchor LoadAnchors(uint index) {
    return anchors[index];
}

int LoadCounters(uint index) {
    return counters[index];
}

uint LoadSocketUsage(uint index) {
    return socketUsage[index];
}

void StoreAnchorPaths(uint index, uint3 value) {
    anchorPaths[index] = value;
}

void StoreSocketUsage(uint index, uint value) {
    socketUsage[index] = value;
}

#endif
