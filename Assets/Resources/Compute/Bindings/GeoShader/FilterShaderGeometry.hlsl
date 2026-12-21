#ifndef ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_BINDINGS
#define ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_BINDINGS

RWStructuredBuffer<uint> SharedScratch;

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

uint LoadShaderPrefix(uint index) {
    uint word = index;
    return SharedScratch[word];
}

uint LoadTriangleIndexOffset(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreFilteredGeometry(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value[0];
    SharedScratch[word + 1] = value[1];
    SharedScratch[word + 2] = value[2];
}

void StoreFilteredIndicies(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
