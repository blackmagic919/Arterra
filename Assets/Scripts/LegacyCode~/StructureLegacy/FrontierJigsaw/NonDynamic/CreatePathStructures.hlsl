#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_CREATEPATHSTRUCTURES_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_CREATEPATHSTRUCTURES_NON_DYNAMIC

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

int LoadBatchPathList(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint2 LoadBatchRanges(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

PathNode LoadBatchVisit(uint index) {
    uint word = index * 2;
    PathNode value;
    value.id = asint(SharedScratch[word]);
    value.visited = SharedScratch[word + 1];
    return value;
}

int LoadCounters(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

pathEnds LoadEndPoints(uint index) {
    uint word = index * 6;
    pathEnds value;
    value.start.x = asint(SharedScratch[word]);
    value.start.y = asint(SharedScratch[word + 1]);
    value.start.z = asint(SharedScratch[word + 2]);
    value.end.x = asint(SharedScratch[word + 3]);
    value.end.y = asint(SharedScratch[word + 4]);
    value.end.z = asint(SharedScratch[word + 5]);
    return value;
}

uint2 LoadPathMeet(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

uint3 LoadPathPrefix(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

uint3 LoadSocketCaps(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

uint LoadSocketUsage(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreDanglingDepths(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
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
