#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/TranscribeStructPoints.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_DYNAMIC

RWStructuredBuffer<structureData> structPoints;
RWStructuredBuffer<uint> counter;
RWStructuredBuffer<cachedStructurePoint> regularCache;
RWStructuredBuffer<uint> regularCacheOffsets;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

uint LoadCounter(uint index) {
    return counter[index];
}

structureData LoadStructPoints(uint index) {
    return structPoints[index];
}

void StoreStructPoints(uint index, structureData value) { structPoints[index] = value; }

uint LoadRegularCacheOffset(uint index) { return regularCacheOffsets[index]; }
void StoreRegularCacheOffset(uint index, uint value) { regularCacheOffsets[index] = value; }
void AddRegularCacheOffset(uint index, out uint previous) { InterlockedAdd(regularCacheOffsets[index], 1u, previous); }

cachedStructurePoint LoadRegularCachePoint(uint index) { return regularCache[index]; }
void StoreRegularCachePoint(uint index, cachedStructurePoint value) { regularCache[index] = value; }

RWStructuredBuffer<genPoint> _MetaMemoryBuffer;
RWStructuredBuffer<structureData> _MemoryBuffer;

void StoreStructurePoint(uint index, structureData value) {
    _MemoryBuffer[index] = value;
}

void StoreMetaPoint(uint index, genPoint value) {
    _MetaMemoryBuffer[index] = value;
}

#endif
