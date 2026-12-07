#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_NON_DYNAMIC)
#define ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_NON_DYNAMIC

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

void StoreFilteredGeometry(uint index, pInfo value) {
    uint word = index * 3;
    SharedScratch[word] = value.axis[0];
    SharedScratch[word + 1] = value.axis[1];
    SharedScratch[word + 2] = value.axis[2];
}

void StoreFilteredIndicies(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
