#include "Assets/Resources/Compute/Bindings/NonDynamic/CGeometry/Deconstructor/ModelIndexLinker.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELINDEXLINKER_DYNAMIC)
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELINDEXLINKER_DYNAMIC

StructuredBuffer<uint> triDict;
StructuredBuffer<uint> counter;
RWStructuredBuffer<uint3> BaseTriangles;

uint3 LoadBaseTriangles(uint index) {
    return BaseTriangles[index];
}

uint LoadCounter(uint index) {
    return counter[index];
}

uint LoadTriDict(uint index) {
    return triDict[index];
}

void StoreBaseTriangles(uint index, uint3 value) {
    BaseTriangles[index] = value;
}

#endif
