#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/SampleAnchors.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SAMPLEANCHORS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_SAMPLEANCHORS_DYNAMIC

RWStructuredBuffer<anchor> anchors;
RWStructuredBuffer<int> anchorDict;
RWStructuredBuffer<int> counters;

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    InterlockedAdd(counters[index], value, original);
}

anchor LoadAnchors(uint index) {
    return anchors[index];
}

void StoreAnchorDict(uint index, int value) {
    anchorDict[index] = value;
}

void StoreAnchorsKept(uint index, int value) {
    anchors[index].kept = value;
}

void StoreAnchorsPos(uint index, int3 value) {
    anchors[index].pos = value;
}

void StoreAnchorsSystem(uint index, int value) {
    anchors[index].system = value;
}

#endif
