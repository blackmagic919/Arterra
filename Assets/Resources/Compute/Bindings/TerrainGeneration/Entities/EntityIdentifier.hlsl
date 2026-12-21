#ifndef ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_BINDINGS
#define ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYIDENTIFIER_BINDINGS

struct entityInfo {
    int3 position;
    uint config;
    uint entityIndex;
};

struct deferredEntity {
    entityInfo entity;
    uint pending;
    uint anyState;
};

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

static const uint CandidateStrideWords = 7;
RWStructuredBuffer<uint> Candidates;
#if !defined(SHARED_HEAP_BINDING)
StructuredBuffer<uint> NeighborMap;
#endif

deferredEntity LoadCandidate(uint index) {
    uint word = index * CandidateStrideWords;
    deferredEntity value;
    value.entity.position = int3(asint(Candidates[word]), asint(Candidates[word + 1]), asint(Candidates[word + 2]));
    value.entity.config = Candidates[word + 3];
    value.entity.entityIndex = Candidates[word + 4];
    value.pending = Candidates[word + 5];
    value.anyState = Candidates[word + 6];
    return value;
}

void StoreCandidate(uint index, deferredEntity value) {
    uint word = index * CandidateStrideWords;
    Candidates[word] = asuint(value.entity.position.x);
    Candidates[word + 1] = asuint(value.entity.position.y);
    Candidates[word + 2] = asuint(value.entity.position.z);
    Candidates[word + 3] = value.entity.config;
    Candidates[word + 4] = value.entity.entityIndex;
    Candidates[word + 5] = value.pending;
    Candidates[word + 6] = value.anyState;
}

uint LoadNeighborMap(uint index) {
#if defined(SHARED_HEAP_BINDING)
    return Candidates[index];
#else
    return NeighborMap[index];
#endif
}

#endif
