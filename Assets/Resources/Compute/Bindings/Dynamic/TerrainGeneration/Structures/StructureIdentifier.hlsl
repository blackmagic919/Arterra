#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureIdentifier.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTUREIDENTIFIER_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTUREIDENTIFIER_DYNAMIC

StructuredBuffer<structInfo> structurePlan;
RWStructuredBuffer<checkInfo> structureChecks;
RWStructuredBuffer<structureData> genStructures;
RWStructuredBuffer<uint> counter;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

uint LoadCounter(uint index) {
    return counter[index];
}

void StoreCounter(uint index, uint value) { counter[index] = value; }

structureData LoadGenStructures(uint index) {
    return genStructures[index];
}

checkInfo LoadStructureChecks(uint index) {
    return structureChecks[index];
}

structInfo LoadStructurePlan(uint index) {
    return structurePlan[index];
}

void StoreGenStructures(uint index, structureData value) {
    genStructures[index] = value;
}

void StoreGenStructuresMeta(uint index, uint value) {
    genStructures[index].meta = value;
}

void StoreStructureChecks(uint index, checkInfo value) {
    structureChecks[index] = value;
}

#endif
