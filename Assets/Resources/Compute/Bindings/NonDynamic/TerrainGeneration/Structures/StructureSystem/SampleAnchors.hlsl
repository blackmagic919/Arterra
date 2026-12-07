#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SAMPLEANCHORS_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SAMPLEANCHORS_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedAdd(SharedScratch[word], asuint(value), previous);
    original = asint(previous);
}

anchor LoadAnchors(uint index) {
    uint word = index * 5;
    anchor value;
    value.pos.x = asint(SharedScratch[word]);
    value.pos.y = asint(SharedScratch[word + 1]);
    value.pos.z = asint(SharedScratch[word + 2]);
    value.system = asint(SharedScratch[word + 3]);
    value.kept = asint(SharedScratch[word + 4]);
    return value;
}

void StoreAnchorDict(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreAnchorsKept(uint index, int value) {
    uint word = index * 5;
    SharedScratch[word + 4] = asuint(value);
}

void StoreAnchorsPos(uint index, int3 value) {
    uint word = index * 5;
    SharedScratch[word] = asuint(value.x);
    SharedScratch[word + 1] = asuint(value.y);
    SharedScratch[word + 2] = asuint(value.z);
}

void StoreAnchorsSystem(uint index, int value) {
    uint word = index * 5;
    SharedScratch[word + 3] = asuint(value);
}

#endif
