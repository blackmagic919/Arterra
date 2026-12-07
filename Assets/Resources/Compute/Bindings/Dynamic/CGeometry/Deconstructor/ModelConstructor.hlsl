#include "Assets/Resources/Compute/Bindings/NonDynamic/CGeometry/Deconstructor/ModelConstructor.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELCONSTRUCTOR_DYNAMIC)
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELCONSTRUCTOR_DYNAMIC

RWStructuredBuffer<uint> counter;
RWStructuredBuffer<vertex> vertexes;
RWStructuredBuffer<pInfo> triangles;
RWStructuredBuffer<uint> triangleDict;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

void StoreTriangleDict(uint index, uint value) {
    triangleDict[index] = value;
}

void StoreTriangles(uint index, pInfo value) {
    triangles[index] = value;
}

void StoreVertexes(uint index, vertex value) {
    vertexes[index] = value;
}

#endif
