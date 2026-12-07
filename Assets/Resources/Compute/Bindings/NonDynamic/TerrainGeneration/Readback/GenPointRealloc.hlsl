#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEN_POINT_REALLOC_NON_DYNAMIC)
#define ARTERRA_GEN_POINT_REALLOC_NON_DYNAMIC

RWStructuredBuffer<uint> SharedHeap;

GenPoint LoadGenPoint(uint index) {
    uint word = index * GENPT_STRIDE_4BYTE;
    GenPoint value;
    value.position = int3(asint(SharedHeap[word]), asint(SharedHeap[word + 1]), asint(SharedHeap[word + 2]));
    value.config = SharedHeap[word + 3];
    value.index = SharedHeap[word + 4];
    return value;
}

void StoreGenPoint(uint index, GenPoint value) {
    uint word = index * GENPT_STRIDE_4BYTE;
    SharedHeap[word] = asuint(value.position.x);
    SharedHeap[word + 1] = asuint(value.position.y);
    SharedHeap[word + 2] = asuint(value.position.z);
    SharedHeap[word + 3] = value.config;
    SharedHeap[word + 4] = value.index;
}

#endif
