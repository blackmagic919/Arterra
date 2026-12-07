#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/GeometryMemorySize.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_GEOMETRYMEMORYSIZE_DYNAMIC)
#define ARTERRA_GEOSHADER_GEOMETRYMEMORYSIZE_DYNAMIC

StructuredBuffer<uint> prefixSizes;
RWStructuredBuffer<uint> counter;
RWStructuredBuffer<uint> SubChunkInfo;
StructuredBuffer<DrawTriangle> DrawTriangles;

void InterlockedAddSubChunkInfo(uint index, uint value) {
    InterlockedAdd(SubChunkInfo[index], value);
}

DrawTriangle LoadDrawTriangles(uint index) {
    return DrawTriangles[index];
}

uint LoadPrefixSizes(uint index) {
    return prefixSizes[index];
}

void StoreCounter(uint index, uint value) {
    counter[index] = value;
}

#endif
