#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_SUBCHUNKINFO_NON_DYNAMIC)
#define ARTERRA_GEOSHADER_SUBCHUNKINFO_NON_DYNAMIC

#include "Assets/Resources/Compute/Utility/ScratchWords.hlsl"

RWStructuredBuffer<uint> SubChunkInfo;

uint LoadSubChunkInfo(uint index) {
    return SubChunkInfo[index];
}

void StoreSubChunkInfo(uint index, uint value) {
    SubChunkInfo[index] = value;
}

void StoreSubChunkCount(uint element, int count) {
    const uint regionStrideWords = 3;
    // The draw shader reads the count from z of the same int3 record.
    SubChunkInfo[ScratchWordIndex(element, regionStrideWords) + 2] = asuint(count);
}

#endif
