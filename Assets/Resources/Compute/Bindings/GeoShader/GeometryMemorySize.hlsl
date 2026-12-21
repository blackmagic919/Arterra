#ifndef ARTERRA_GEOSHADER_GEOMETRYMEMORYSIZE_BINDINGS
#define ARTERRA_GEOSHADER_GEOMETRYMEMORYSIZE_BINDINGS

struct DrawTriangle{
    uint3 vertices[3];
    uint BaseSCInd;
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddSubChunkInfo(uint index, uint value) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value);
}

DrawTriangle LoadDrawTriangles(uint index) {
    uint word = index * 10;
    DrawTriangle value;
    value.vertices[0].x = SharedScratch[word];
    value.vertices[0].y = SharedScratch[word + 1];
    value.vertices[0].z = SharedScratch[word + 2];
    value.vertices[1].x = SharedScratch[word + 3];
    value.vertices[1].y = SharedScratch[word + 4];
    value.vertices[1].z = SharedScratch[word + 5];
    value.vertices[2].x = SharedScratch[word + 6];
    value.vertices[2].y = SharedScratch[word + 7];
    value.vertices[2].z = SharedScratch[word + 8];
    value.BaseSCInd = SharedScratch[word + 9];
    return value;
}

uint LoadPrefixSizes(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreCounter(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
