#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/SanitatePathBatches.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SANITATEPATHBATCHES_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SANITATEPATHBATCHES_DYNAMIC

StructuredBuffer<int> anchorDict;
RWStructuredBuffer<anchor> anchors;
RWStructuredBuffer<uint3> anchorPaths;
RWStructuredBuffer<pathEnds> endPoints;
StructuredBuffer<uint2> pathMeet;
RWStructuredBuffer<uint> anchorConnections;
RWStructuredBuffer<uint3> SocketCaps;
RWStructuredBuffer<int> counters;
RWStructuredBuffer<intermediateStructureData> genStructures;
RWStructuredBuffer<uint> socketUsage;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

void InterlockedMaxSocketUsageWithOriginal(uint index, uint value, out uint original) {
    InterlockedMax(socketUsage[index], value, original);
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

uint2 LoadPathMeet(uint index) {
    return pathMeet[index];
}

uint LoadSocketUsage(uint index) {
    return socketUsage[index];
}

void StoreAnchorsStct(uint index, int value) {
    anchors[index].stct = value;
}

void StoreEndPoints(uint index, pathEnds value) {
    endPoints[index] = value;
}

void StoreGenStructures(uint index, intermediateStructureData value) {
    genStructures[index] = value;
}

void StoreSocketCaps(uint index, uint3 value) {
    SocketCaps[index] = value;
}

#endif
