#ifndef ARTERRA_GEOSHADER_GEODRAWARGS_INCLUDED
#define ARTERRA_GEOSHADER_GEODRAWARGS_INCLUDED

StructuredBuffer<uint> SubChunkCounts;

int3 LoadSubChunkCount(uint index) {
    uint word = index * 3;
    return asint(uint3(SubChunkCounts[word], SubChunkCounts[word + 1], SubChunkCounts[word + 2]));
}

#endif
