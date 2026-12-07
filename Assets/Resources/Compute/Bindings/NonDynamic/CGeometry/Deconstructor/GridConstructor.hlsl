#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDCONSTRUCTOR_NON_DYNAMIC)
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDCONSTRUCTOR_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

void StoreIndexBuffer(uint index, uint4 value) {
    uint word = index * 4;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
    SharedScratch[word + 3] = value.w;
}

void StoreVertexBuffer(uint index, int3 value) {
    uint word = index * 3;
    SharedScratch[word] = asuint(value.x);
    SharedScratch[word + 1] = asuint(value.y);
    SharedScratch[word + 2] = asuint(value.z);
}

#endif
