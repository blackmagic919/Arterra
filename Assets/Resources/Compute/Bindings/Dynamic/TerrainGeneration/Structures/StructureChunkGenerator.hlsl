#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureChunkGenerator.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_STRUCTURE_CHUNK_GENERATOR_DYNAMIC)
#define ARTERRA_STRUCTURE_CHUNK_GENERATOR_DYNAMIC

RWStructuredBuffer<uint> counter;
RWStructuredBuffer<structureData> mapPlacements;
RWStructuredBuffer<mapData> chunkData;

void InterlockedAddPlacementCount(uint index, out uint original) {
    InterlockedAdd(counter[index], 1, original);
}

uint LoadPlacementCount(uint index) {
    return counter[index];
}

void StoreMapPlacement(uint index, structureData value) {
    mapPlacements[index] = value;
}

structureData LoadMapPlacement(uint index) {
    return mapPlacements[index];
}

mapData LoadPlacementMapData(uint index) {
    return chunkData[index];
}

void StorePlacementMapData(uint index, mapData value) {
    chunkData[index] = value;
}

void MergeMapData(uint index, uint density, uint viscosity, uint material) {
    InterlockedMax(chunkData[index].density, density);
    InterlockedMax(chunkData[index].viscosity, viscosity);
    InterlockedMax(chunkData[index].material, material);
}

#endif
