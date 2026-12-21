#ifndef ARTERRA_GEOSHADER_SHADERMATSIZECOUNTER_BINDINGS
#define ARTERRA_GEOSHADER_SHADERMATSIZECOUNTER_BINDINGS

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddShaderIndexOffsetWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreTriangleIndexOffset(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
