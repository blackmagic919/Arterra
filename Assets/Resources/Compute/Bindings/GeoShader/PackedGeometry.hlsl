#ifndef ARTERRA_GEOSHADER_PACKEDGEOMETRY_INCLUDED
#define ARTERRA_GEOSHADER_PACKEDGEOMETRY_INCLUDED

StructuredBuffer<uint> _StorageMemory;

uint3 LoadPackedVertex(uint triangleIndex, uint corner) {
    uint word = triangleIndex * 9 + corner * 3;
    return uint3(_StorageMemory[word], _StorageMemory[word + 1], _StorageMemory[word + 2]);
}

#endif
