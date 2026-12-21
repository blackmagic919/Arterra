#ifndef ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTUREIDENTIFIER_BINDINGS
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTUREIDENTIFIER_BINDINGS

struct structInfo{
    int3 position;
    uint LoD;
};

struct checkInfo{
    uint checkIndex;
    uint structureIndex;
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

void StoreCounter(uint index, uint value) { SharedScratch[index] = value; }

structureData LoadGenStructures(uint index) {
    uint word = index * 4;
    structureData value;
    value.structurePos.x = asfloat(SharedScratch[word]);
    value.structurePos.y = asfloat(SharedScratch[word + 1]);
    value.structurePos.z = asfloat(SharedScratch[word + 2]);
    value.meta = SharedScratch[word + 3];
    return value;
}

checkInfo LoadStructureChecks(uint index) {
    uint word = index * 2;
    checkInfo value;
    value.checkIndex = SharedScratch[word];
    value.structureIndex = SharedScratch[word + 1];
    return value;
}

structInfo LoadStructurePlan(uint index) {
    uint word = index * 4;
    structInfo value;
    value.position.x = asint(SharedScratch[word]);
    value.position.y = asint(SharedScratch[word + 1]);
    value.position.z = asint(SharedScratch[word + 2]);
    value.LoD = SharedScratch[word + 3];
    return value;
}

void StoreGenStructures(uint index, structureData value) {
    uint word = index * 4;
    SharedScratch[word] = asuint(value.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structurePos.z);
    SharedScratch[word + 3] = value.meta;
}

void StoreGenStructuresMeta(uint index, uint value) {
    uint word = index * 4;
    SharedScratch[word + 3] = value;
}

void StoreStructureChecks(uint index, checkInfo value) {
    uint word = index * 2;
    SharedScratch[word] = value.checkIndex;
    SharedScratch[word + 1] = value.structureIndex;
}

#endif
