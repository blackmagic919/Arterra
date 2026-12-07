#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/ShaderMatSizeCounter.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_SHADERMATSIZECOUNTER_DYNAMIC)
#define ARTERRA_GEOSHADER_SHADERMATSIZECOUNTER_DYNAMIC

StructuredBuffer<uint> counter;
RWStructuredBuffer<uint> triangleIndexOffset;
RWStructuredBuffer<uint> shaderIndexOffset;

void InterlockedAddShaderIndexOffsetWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(shaderIndexOffset[index], value, original);
}

uint LoadCounter(uint index) {
    return counter[index];
}

void StoreTriangleIndexOffset(uint index, uint value) {
    triangleIndexOffset[index] = value;
}

#endif
