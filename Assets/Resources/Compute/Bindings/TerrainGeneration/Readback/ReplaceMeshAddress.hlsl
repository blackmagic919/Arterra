#ifndef ARTERRA_TERRAINGENERATION_READBACK_REPLACEMESHADDRESS_INCLUDED
#define ARTERRA_TERRAINGENERATION_READBACK_REPLACEMESHADDRESS_INCLUDED

RWStructuredBuffer<uint> MeshAddresses;
RWStructuredBuffer<uint> ChunkOffsets;

void StoreMeshAddress(uint index, uint3 value) {
    uint word = index * 3;
    MeshAddresses[word] = value.x;
    MeshAddresses[word + 1] = value.y;
    MeshAddresses[word + 2] = value.z;
}

void StoreChunkOffset(uint index, int3 value) {
    uint word = index * 3;
    ChunkOffsets[word] = asuint(value.x);
    ChunkOffsets[word + 1] = asuint(value.y);
    ChunkOffsets[word + 2] = asuint(value.z);
}

#endif
