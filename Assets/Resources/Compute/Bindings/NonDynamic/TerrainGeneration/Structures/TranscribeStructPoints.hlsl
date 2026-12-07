#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

structureInfo LoadStructPoints(uint index) {
    uint word = index * 4;
    structureInfo value;
    value.structurePos.x = asfloat(SharedScratch[word]);
    value.structurePos.y = asfloat(SharedScratch[word + 1]);
    value.structurePos.z = asfloat(SharedScratch[word + 2]);
    value.meta = SharedScratch[word + 3];
    return value;
}

#if defined(SHARED_HEAP_BINDING)
RWStructuredBuffer<uint> SharedHeap;
#else
RWStructuredBuffer<genPoint> _MetaMemoryBuffer;
RWStructuredBuffer<structureInfo> _MemoryBuffer;
#endif

void StoreStructurePoint(uint index, structureInfo value) {
#if defined(SHARED_HEAP_BINDING)
    uint word = index * 4;
    SharedHeap[word] = asuint(value.structurePos.x);
    SharedHeap[word + 1] = asuint(value.structurePos.y);
    SharedHeap[word + 2] = asuint(value.structurePos.z);
    SharedHeap[word + 3] = value.meta;
#else
    _MemoryBuffer[index] = value;
#endif
}

void StoreMetaPoint(uint index, genPoint value) {
#if defined(SHARED_HEAP_BINDING)
    uint word = index * 5;
    SharedHeap[word] = asuint(value.position.x);
    SharedHeap[word + 1] = asuint(value.position.y);
    SharedHeap[word + 2] = asuint(value.position.z);
    SharedHeap[word + 3] = value.config;
    SharedHeap[word + 4] = value.index;
#else
    _MetaMemoryBuffer[index] = value;
#endif
}

#endif
