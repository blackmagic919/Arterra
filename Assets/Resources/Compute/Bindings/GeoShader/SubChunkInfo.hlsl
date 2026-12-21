#ifndef ARTERRA_GEOSHADER_SUBCHUNKINFO_BINDINGS
#define ARTERRA_GEOSHADER_SUBCHUNKINFO_BINDINGS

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
    SubChunkInfo[element * regionStrideWords + 2] = asuint(count);
}

StructuredBuffer<uint> SubChunkRegions;

int3 LoadSubChunkRegion(uint index) {
    uint word = index * 3;
    return asint(uint3(SubChunkRegions[word], SubChunkRegions[word + 1], SubChunkRegions[word + 2]));
}

#endif
