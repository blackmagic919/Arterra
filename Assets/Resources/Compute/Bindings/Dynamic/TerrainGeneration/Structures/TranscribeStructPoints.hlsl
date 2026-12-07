#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/TranscribeStructPoints.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_DYNAMIC

StructuredBuffer<structureInfo> structPoints;
RWStructuredBuffer<uint> counter;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

uint LoadCounter(uint index) {
    return counter[index];
}

structureInfo LoadStructPoints(uint index) {
    return structPoints[index];
}

RWStructuredBuffer<genPoint> _MetaMemoryBuffer;
RWStructuredBuffer<structureInfo> _MemoryBuffer;

void StoreStructurePoint(uint index, structureInfo value) {
    _MemoryBuffer[index] = value;
}

void StoreMetaPoint(uint index, genPoint value) {
    _MetaMemoryBuffer[index] = value;
}

#endif
