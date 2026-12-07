#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureLODSampler.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_DYNAMIC

RWStructuredBuffer<structurePoint> structures;
RWStructuredBuffer<uint> counter;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

void StoreStructures(uint index, structurePoint value) {
    structures[index] = value;
}

#endif
