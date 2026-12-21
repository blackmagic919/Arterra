#ifndef ARTERRA_TERRAINGENERATION_BASEGENERATION_CUSTOMMODELS_BINDINGS
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_CUSTOMMODELS_BINDINGS

struct vertex {
    float3 position;
#ifndef COMPACT_MODEL_VERTICES
    float3 normal;
#endif
    int2 material;
};

RWStructuredBuffer<uint> SharedScratch;

#if defined(EXTERNAL_MAP_BINDING)
StructuredBuffer<uint> MapData;
#endif

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint2 LoadChunkModels(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

uint LoadMapData(uint index) {
#if defined(EXTERNAL_MAP_BINDING)
    return MapData[index];
#else
    uint word = index;
    return SharedScratch[word];
#endif
}

uint LoadModelDict(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreChunkModels(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void StoreModelDict(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

void StoreTriangles(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

void StoreVertexes(uint index, vertex value) {
#if defined(COMPACT_MODEL_VERTICES)
    uint word = index * 5;
    SharedScratch[word + 3] = asuint(value.material.x);
    SharedScratch[word + 4] = asuint(value.material.y);
#else
    uint word = index * 8;
    SharedScratch[word + 3] = asuint(value.normal.x);
    SharedScratch[word + 4] = asuint(value.normal.y);
    SharedScratch[word + 5] = asuint(value.normal.z);
    SharedScratch[word + 6] = asuint(value.material.x);
    SharedScratch[word + 7] = asuint(value.material.y);
#endif
    SharedScratch[word] = asuint(value.position.x);
    SharedScratch[word + 1] = asuint(value.position.y);
    SharedScratch[word + 2] = asuint(value.position.z);
}

StructuredBuffer<uint> Metadata;

uint2 LoadMetadata(uint index) {
    uint word = index * 2;
    return uint2(Metadata[word], Metadata[word + 1]);
}

#endif
