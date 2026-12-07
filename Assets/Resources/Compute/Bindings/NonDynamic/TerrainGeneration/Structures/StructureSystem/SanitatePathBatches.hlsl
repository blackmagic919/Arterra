#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SANITATEPATHBATCHES_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SANITATEPATHBATCHES_NON_DYNAMIC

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

void InterlockedOrAnchorConnections(uint index, uint value) {
    uint word = index;
    InterlockedOr(SharedScratch[word], value);
}

uint LoadAnchorConnections(uint index) {
    uint word = index;
    return SharedScratch[word];
}

int LoadAnchorDict(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint3 LoadAnchorPaths(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

anchor LoadAnchors(uint index) {
    uint word = index * 5;
    anchor value;
    value.pos.x = asint(SharedScratch[word]);
    value.pos.y = asint(SharedScratch[word + 1]);
    value.pos.z = asint(SharedScratch[word + 2]);
    value.system = asint(SharedScratch[word + 3]);
    value.stct = asint(SharedScratch[word + 4]);
    return value;
}

int LoadCounters(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint2 LoadPathMeet(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

uint LoadSocketUsage(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreAnchorsStct(uint index, int value) {
    uint word = index * 5;
    SharedScratch[word + 4] = asuint(value);
}

void StoreEndPoints(uint index, pathEnds value) {
    uint word = index * 6;
    SharedScratch[word] = asuint(value.start.x);
    SharedScratch[word + 1] = asuint(value.start.y);
    SharedScratch[word + 2] = asuint(value.start.z);
    SharedScratch[word + 3] = asuint(value.end.x);
    SharedScratch[word + 4] = asuint(value.end.y);
    SharedScratch[word + 5] = asuint(value.end.z);
}

void StoreGenStructures(uint index, intermediateStructureData value) {
    uint word = index * 6;
    SharedScratch[word] = asuint(value.structure.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structure.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structure.structurePos.z);
    SharedScratch[word + 3] = value.structure.meta;
    SharedScratch[word + 4] = value.info.x;
    SharedScratch[word + 5] = value.info.y;
}

void StoreSocketCaps(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

#endif
