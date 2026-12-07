#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/TranscribeGeometry.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_TRANSCRIBEGEOMETRY_DYNAMIC)
#define ARTERRA_GEOSHADER_TRANSCRIBEGEOMETRY_DYNAMIC

StructuredBuffer<DrawTriangle> DrawTriangles;
StructuredBuffer<uint> ShaderPrefixes;
RWStructuredBuffer<uint> SubChunkInfo;
StructuredBuffer<pInfo> SortedTriangles;
StructuredBuffer<uint> counter;

void InterlockedAddSubChunkInfoWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(SubChunkInfo[index], value, original);
}

uint LoadCounter(uint index) {
    return counter[index];
}

DrawTriangle LoadDrawTriangles(uint index) {
    return DrawTriangles[index];
}

uint LoadShaderPrefixes(uint index) {
    return ShaderPrefixes[index];
}

pInfo LoadSortedTriangles(uint index) {
    return SortedTriangles[index];
}

uint LoadSubChunkInfo(uint index) {
    return SubChunkInfo[index];
}

#endif
