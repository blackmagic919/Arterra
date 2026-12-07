#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_STRUCTUREPOSTPROCESS_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_STRUCTUREPOSTPROCESS_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedAdd(SharedScratch[word], asuint(value), previous);
    original = asint(previous);
}

void InterlockedCompareExchangeBinHeadsWithOriginal(uint index, int compareValue, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedCompareExchange(SharedScratch[word], asuint(compareValue), asuint(value), previous);
    original = asint(previous);
}

void InterlockedMinDanglingDepthsX(uint index, uint value) {
    uint word = index * 2;
    InterlockedMin(SharedScratch[word], value);
}

void InterlockedMinMaxDepths(uint index, int value) {
    uint word = index;
    uint observed = SharedScratch[word];
    [allow_uav_condition]
    while (value < asint(observed)) {
        uint previous;
        InterlockedCompareExchange(SharedScratch[word], observed, asuint(value), previous);
        if (previous == observed) break;
        observed = previous;
    }
}

int LoadBinHeads(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

BinNode LoadBinList(uint index) {
    uint word = index * 2;
    BinNode value;
    value.prev = asint(SharedScratch[word]);
    value.structIndex = asint(SharedScratch[word + 1]);
    return value;
}

int LoadCounters(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint2 LoadDanglingDepths(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

intermediateStructureData LoadIntermediateStructures(uint index) {
    uint word = index * 6;
    intermediateStructureData value;
    value.structure.structurePos.x = asfloat(SharedScratch[word]);
    value.structure.structurePos.y = asfloat(SharedScratch[word + 1]);
    value.structure.structurePos.z = asfloat(SharedScratch[word + 2]);
    value.structure.meta = SharedScratch[word + 3];
    value.info.x = SharedScratch[word + 4];
    value.info.y = SharedScratch[word + 5];
    return value;
}

int LoadMaxDepths(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

void StoreBinHeads(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreBinListPrev(uint index, int value) {
    uint word = index * 2;
    SharedScratch[word] = asuint(value);
}

void StoreBinListStructIndex(uint index, int value) {
    uint word = index * 2;
    SharedScratch[word + 1] = asuint(value);
}

void StoreCounters(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreFinalStructures(uint index, structureData value) {
    uint word = index * 4;
    SharedScratch[word] = asuint(value.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structurePos.z);
    SharedScratch[word + 3] = value.meta;
}

void StoreMaxDepths(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

#endif
