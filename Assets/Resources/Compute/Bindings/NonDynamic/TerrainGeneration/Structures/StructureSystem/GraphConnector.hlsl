#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_GRAPHCONNECTOR_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_GRAPHCONNECTOR_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedAdd(SharedScratch[word], asuint(value), previous);
    original = asint(previous);
}

void InterlockedMaxSocketUsageWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedMax(SharedScratch[word], value, original);
}

int LoadAnchorDict(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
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

int LoadCounters(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint LoadSocketUsage(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreAnchorPaths(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

void StoreSocketUsage(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
