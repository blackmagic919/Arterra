#ifndef ARTERRA_GEOSHADER_REGISTRY_SNOWTESSEL_BINDINGS
#define ARTERRA_GEOSHADER_REGISTRY_SNOWTESSEL_BINDINGS

struct PackedTriangle{
    uint3 vertices[3];
    uint BaseSCInd;
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCountersWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounters(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreDrawTriangles(uint index, PackedTriangle value) {
    uint word = index * 10;
    SharedScratch[word] = value.vertices[0].x;
    SharedScratch[word + 1] = value.vertices[0].y;
    SharedScratch[word + 2] = value.vertices[0].z;
    SharedScratch[word + 3] = value.vertices[1].x;
    SharedScratch[word + 4] = value.vertices[1].y;
    SharedScratch[word + 5] = value.vertices[1].z;
    SharedScratch[word + 6] = value.vertices[2].x;
    SharedScratch[word + 7] = value.vertices[2].y;
    SharedScratch[word + 8] = value.vertices[2].z;
    SharedScratch[word + 9] = value.BaseSCInd;
}

uint bSTART_sChunkI;

uint GetDetailLevel(uint index) {
    return SharedScratch[bSTART_sChunkI + index];
}

#endif
