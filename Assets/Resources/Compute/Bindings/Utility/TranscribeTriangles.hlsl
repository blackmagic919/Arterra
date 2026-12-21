#ifndef ARTERRA_TRANSCRIBETRIANGLES_INCLUDED
#define ARTERRA_TRANSCRIBETRIANGLES_INCLUDED

StructuredBuffer<uint> BaseTriangles;
RWStructuredBuffer<uint> _MemoryBuffer;

uint3 LoadBaseTriangle(uint index) {
    uint word = index * 3;
    return uint3(BaseTriangles[word], BaseTriangles[word + 1], BaseTriangles[word + 2]);
}

void StoreTriangle(uint index, uint3 value) {
    uint word = index * 3;
    _MemoryBuffer[word] = value.x;
    _MemoryBuffer[word + 1] = value.y;
    _MemoryBuffer[word + 2] = value.z;
}

#endif
