#ifndef ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_BINDINGS
#define ARTERRA_TERRAINGENERATION_STRUCTURES_TRANSCRIBESTRUCTPOINTS_BINDINGS

struct genPoint {
    int3 position;
    uint config;
    uint index;
};

struct cachedStructurePoint {
    int3 position;
    uint meta;
};

RWStructuredBuffer<uint> SharedScratch;
RWStructuredBuffer<uint> regularCacheWords;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

structureData LoadStructPoints(uint index) {
    uint word = index * 4;
    structureData value;
    value.structurePos.x = asfloat(SharedScratch[word]);
    value.structurePos.y = asfloat(SharedScratch[word + 1]);
    value.structurePos.z = asfloat(SharedScratch[word + 2]);
    value.meta = SharedScratch[word + 3];
    return value;
}

void StoreStructPoints(uint index, structureData value) {
    uint word = index * 4u;
    SharedScratch[word] = asuint(value.structurePos.x);
    SharedScratch[word + 1u] = asuint(value.structurePos.y);
    SharedScratch[word + 2u] = asuint(value.structurePos.z);
    SharedScratch[word + 3u] = value.meta;
}

uint LoadRegularCacheOffset(uint index) { return regularCacheWords[index]; }
void StoreRegularCacheOffset(uint index, uint value) { regularCacheWords[index] = value; }
void AddRegularCacheOffset(uint index, out uint previous) { InterlockedAdd(regularCacheWords[index], 1u, previous); }

cachedStructurePoint LoadRegularCachePoint(uint index) {
    uint word = index * 4u;
    cachedStructurePoint value;
    value.position = asint(uint3(regularCacheWords[word], regularCacheWords[word + 1u], regularCacheWords[word + 2u]));
    value.meta = regularCacheWords[word + 3u];
    return value;
}

void StoreRegularCachePoint(uint index, cachedStructurePoint value) {
    uint word = index * 4u;
    regularCacheWords[word] = asuint(value.position.x);
    regularCacheWords[word + 1u] = asuint(value.position.y);
    regularCacheWords[word + 2u] = asuint(value.position.z);
    regularCacheWords[word + 3u] = value.meta;
}

RWStructuredBuffer<uint> _MemoryBuffer;
#if defined(SHARED_HEAP_BINDING)
#define _MetaMemoryBuffer _MemoryBuffer
#else
RWStructuredBuffer<uint> _MetaMemoryBuffer;
#endif

void StoreStructurePoint(uint index, structureData value) {
    uint word = index * 4;
    _MemoryBuffer[word] = asuint(value.structurePos.x);
    _MemoryBuffer[word + 1] = asuint(value.structurePos.y);
    _MemoryBuffer[word + 2] = asuint(value.structurePos.z);
    _MemoryBuffer[word + 3] = value.meta;
}

void StoreMetaPoint(uint index, genPoint value) {
    uint word = index * 5;
    _MetaMemoryBuffer[word] = asuint(value.position.x);
    _MetaMemoryBuffer[word + 1] = asuint(value.position.y);
    _MetaMemoryBuffer[word + 2] = asuint(value.position.z);
    _MetaMemoryBuffer[word + 3] = value.config;
    _MetaMemoryBuffer[word + 4] = value.index;
}

#endif
