#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

int LoadBiomeMap(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

entityInfo LoadChunkEntities(uint index) {
    uint word = index * 5;
    entityInfo value;
    value.position.x = asint(SharedScratch[word]);
    value.position.y = asint(SharedScratch[word + 1]);
    value.position.z = asint(SharedScratch[word + 2]);
    value.config = SharedScratch[word + 3];
    value.entityIndex = SharedScratch[word + 4];
    return value;
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreChunkEntities(uint index, entityInfo value) {
    uint word = index * 5;
    SharedScratch[word] = asuint(value.position.x);
    SharedScratch[word + 1] = asuint(value.position.y);
    SharedScratch[word + 2] = asuint(value.position.z);
    SharedScratch[word + 3] = value.config;
    SharedScratch[word + 4] = value.entityIndex;
}

void StoreCounter(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#if defined(SHARED_HEAP_BINDING)
RWStructuredBuffer<uint> SharedHeap;
static const uint CandidateStrideWords = 7;
#else
RWStructuredBuffer<deferredEntity> Candidates;
StructuredBuffer<uint> NeighborMap;
#endif

deferredEntity LoadCandidate(uint index) {
#if defined(SHARED_HEAP_BINDING)
    uint word = index * CandidateStrideWords;
    deferredEntity value;
    value.entity.position = int3(asint(SharedHeap[word]), asint(SharedHeap[word + 1]), asint(SharedHeap[word + 2]));
    value.entity.config = SharedHeap[word + 3];
    value.entity.entityIndex = SharedHeap[word + 4];
    value.pending = SharedHeap[word + 5];
    value.anyState = SharedHeap[word + 6];
    return value;
#else
    return Candidates[index];
#endif
}

void StoreCandidate(uint index, deferredEntity value) {
#if defined(SHARED_HEAP_BINDING)
    uint word = index * CandidateStrideWords;
    SharedHeap[word] = asuint(value.entity.position.x);
    SharedHeap[word + 1] = asuint(value.entity.position.y);
    SharedHeap[word + 2] = asuint(value.entity.position.z);
    SharedHeap[word + 3] = value.entity.config;
    SharedHeap[word + 4] = value.entity.entityIndex;
    SharedHeap[word + 5] = value.pending;
    SharedHeap[word + 6] = value.anyState;
#else
    Candidates[index] = value;
#endif
}

uint LoadNeighborMap(uint index) {
#if defined(SHARED_HEAP_BINDING)
    return SharedHeap[index];
#else
    return NeighborMap[index];
#endif
}

#endif
