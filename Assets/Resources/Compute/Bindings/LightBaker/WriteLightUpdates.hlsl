#ifndef ARTERRA_WRITELIGHTUPDATES_INCLUDED
#define ARTERRA_WRITELIGHTUPDATES_INCLUDED

RWStructuredBuffer<uint> CurUpdateSubChunks;

void StoreLightUpdate(uint index, uint2 value) {
    uint word = index * 2;
    CurUpdateSubChunks[word] = value.x;
    CurUpdateSubChunks[word + 1] = value.y;
}

#endif
