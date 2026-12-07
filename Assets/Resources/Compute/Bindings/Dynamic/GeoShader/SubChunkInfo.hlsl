#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/SubChunkInfo.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_SUBCHUNKINFO_DYNAMIC)
#define ARTERRA_GEOSHADER_SUBCHUNKINFO_DYNAMIC

RWStructuredBuffer<uint> SubChunkInfo;
RWStructuredBuffer<int3> SubChunkCounts;

uint LoadSubChunkInfo(uint index) {
    return SubChunkInfo[index];
}

void StoreSubChunkInfo(uint index, uint value) {
    SubChunkInfo[index] = value;
}

void StoreSubChunkCount(uint element, int count) {
    SubChunkCounts[element].z = count;
}

#endif
