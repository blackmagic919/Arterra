#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/BaseGeneration/CustomModels.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_BASEGENERATION_CUSTOMMODELS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_CUSTOMMODELS_DYNAMIC

StructuredBuffer<uint> MapData;
RWStructuredBuffer<uint> modelDict;
RWStructuredBuffer<uint2> chunkModels;
RWStructuredBuffer<vertex> vertexes;
RWStructuredBuffer<uint3> triangles;
RWStructuredBuffer<uint> counter;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

uint2 LoadChunkModels(uint index) {
    return chunkModels[index];
}

uint LoadCounter(uint index) {
    return counter[index];
}

uint LoadMapData(uint index) {
    return MapData[index];
}

uint LoadModelDict(uint index) {
    return modelDict[index];
}

void StoreChunkModels(uint index, uint2 value) {
    chunkModels[index] = value;
}

void StoreModelDict(uint index, uint value) {
    modelDict[index] = value;
}

void StoreTriangles(uint index, uint3 value) {
    triangles[index] = value;
}

void StoreVertexes(uint index, vertex value) {
    vertexes[index] = value;
}

#endif
