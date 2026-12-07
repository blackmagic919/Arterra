#include "Assets/Resources/Compute/Bindings/NonDynamic/CGeometry/Deconstructor/GridConstructor.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDCONSTRUCTOR_DYNAMIC)
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDCONSTRUCTOR_DYNAMIC

RWStructuredBuffer<uint> counter;
RWStructuredBuffer<uint4> IndexBuffer;
RWStructuredBuffer<int3> VertexBuffer;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(counter[index], value, original);
}

void StoreIndexBuffer(uint index, uint4 value) {
    IndexBuffer[index] = value;
}

void StoreVertexBuffer(uint index, int3 value) {
    VertexBuffer[index] = value;
}

#endif
