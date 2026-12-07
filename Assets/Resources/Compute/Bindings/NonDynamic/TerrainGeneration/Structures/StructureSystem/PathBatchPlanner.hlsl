#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_PATHBATCHPLANNER_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_PATHBATCHPLANNER_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

uint2 LoadBatchPrefix(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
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

uint3 LoadPathPrefix(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

void StoreBatchPathList(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreBatchPrefix(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void StoreBatchRanges(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void StoreBatchVisit(uint index, PathNode value) {
    uint word = index * 2;
    SharedScratch[word] = asuint(value.id);
    SharedScratch[word + 1] = value.visited;
}

void StorePathMeet(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void StorePathPrefix(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

#endif
