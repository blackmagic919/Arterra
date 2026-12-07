#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/FilterShaderGeometry.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_DYNAMIC)
#define ARTERRA_GEOSHADER_FILTERSHADERGEOMETRY_DYNAMIC

StructuredBuffer<uint> counter;
StructuredBuffer<uint> triangleIndexOffset;
StructuredBuffer<uint> shaderPrefix;
RWStructuredBuffer<uint> filteredIndicies;
RWStructuredBuffer<pInfo> filteredGeometry;

uint LoadCounter(uint index) {
    return counter[index];
}

uint LoadShaderPrefix(uint index) {
    return shaderPrefix[index];
}

uint LoadTriangleIndexOffset(uint index) {
    return triangleIndexOffset[index];
}

void StoreFilteredGeometry(uint index, pInfo value) {
    filteredGeometry[index] = value;
}

void StoreFilteredIndicies(uint index, uint value) {
    filteredIndicies[index] = value;
}

#endif
