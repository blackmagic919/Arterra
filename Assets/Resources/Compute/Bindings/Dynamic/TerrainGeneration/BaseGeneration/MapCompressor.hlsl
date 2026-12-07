#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/BaseGeneration/MapCompressor.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_BASEGENERATION_MAPCOMPRESSOR_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_MAPCOMPRESSOR_DYNAMIC

RWStructuredBuffer<uint> chunkData;
StructuredBuffer<mapData> rawData;

mapData LoadRawData(uint index) {
    return rawData[index];
}

void StoreChunkData(uint index, uint value) {
    chunkData[index] = value;
}

#endif
