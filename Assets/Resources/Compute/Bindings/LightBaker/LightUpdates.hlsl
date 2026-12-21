#ifndef ARTERRA_LIGHTUPDATES_INCLUDED
#define ARTERRA_LIGHTUPDATES_INCLUDED

StructuredBuffer<uint> CurUpdateSubChunks;

uint2 LoadLightUpdate(uint index) {
    uint word = index * 2;
    return uint2(CurUpdateSubChunks[word], CurUpdateSubChunks[word + 1]);
}

#endif
