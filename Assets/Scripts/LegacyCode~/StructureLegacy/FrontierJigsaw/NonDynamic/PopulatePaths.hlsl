#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_POPULATEPATHS_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_POPULATEPATHS_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedAdd(SharedScratch[word], asuint(value), previous);
    original = asint(previous);
}

void InterlockedMaxBatchVisitVisitedWithOriginal(uint index, uint value, out uint original) {
    uint word = index * 2;
    InterlockedMax(SharedScratch[word + 1], value, original);
}

void InterlockedMaxPathMeetY(uint index, uint value) {
    uint word = index * 2;
    InterlockedMax(SharedScratch[word + 1], value);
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

uint LoadFrontierBuffer(uint index) {
    uint word = index;
    return SharedScratch[word];
}

uint3 LoadPathPrefix(uint index) {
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

void StoreBatchVisit(uint index, PathNode value) {
    uint word = index * 2;
    SharedScratch[word] = asuint(value.id);
    SharedScratch[word + 1] = value.visited;
}

void StoreBatchVisitId(uint index, int value) {
    uint word = index * 2;
    SharedScratch[word] = asuint(value);
}

void StoreBatchVisitVisited(uint index, uint value) {
    uint word = index * 2;
    SharedScratch[word + 1] = value;
}

void StoreFrontierBuffer(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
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

void StorePathMeet(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void StorePathMeetX(uint index, uint value) {
    uint word = index * 2;
    SharedScratch[word] = value;
}

#endif
