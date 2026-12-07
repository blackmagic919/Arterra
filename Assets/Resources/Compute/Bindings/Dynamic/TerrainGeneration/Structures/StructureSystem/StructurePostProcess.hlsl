#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/StructurePostProcess.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_STRUCTUREPOSTPROCESS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_STRUCTUREPOSTPROCESS_DYNAMIC

RWStructuredBuffer<int> counters;
StructuredBuffer<intermediateStructureData> intermediateStructures;
RWStructuredBuffer<structureData> finalStructures;
RWStructuredBuffer<int> binHeads;
RWStructuredBuffer<BinNode> binList;
RWStructuredBuffer<int> maxDepths;
RWStructuredBuffer<uint2> danglingDepths;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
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

int LoadCounters(uint index) {
    return counters[index];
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

#endif
