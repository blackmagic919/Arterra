#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Entities/EntityIdentifier.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_DYNAMIC

RWStructuredBuffer<uint> counter;
StructuredBuffer<int> BiomeMap;
RWStructuredBuffer<entityInfo> chunkEntities;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

int LoadBiomeMap(uint index) {
    return BiomeMap[index];
}

entityInfo LoadChunkEntities(uint index) {
    return chunkEntities[index];
}

uint LoadCounter(uint index) {
    return counter[index];
}

void StoreChunkEntities(uint index, entityInfo value) {
    chunkEntities[index] = value;
}

void StoreCounter(uint index, uint value) {
    counter[index] = value;
}

RWStructuredBuffer<deferredEntity> Candidates;
StructuredBuffer<uint> NeighborMap;

deferredEntity LoadCandidate(uint index) {
    return Candidates[index];
}

void StoreCandidate(uint index, deferredEntity value) {
    Candidates[index] = value;
}

uint LoadNeighborMap(uint index) {
    return NeighborMap[index];
}

#endif
