#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELINDEXLINKER_NON_DYNAMIC)
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELINDEXLINKER_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

uint3 LoadBaseTriangles(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

uint LoadTriDict(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreBaseTriangles(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

#endif
