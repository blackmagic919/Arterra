#ifndef ARTERRA_WRITECHUNKADDRESS_INCLUDED
#define ARTERRA_WRITECHUNKADDRESS_INCLUDED

#include "Assets/Resources/Compute/MapData/CCoordHash.hlsl"

RWStructuredBuffer<uint> _ChunkAddressDict;

void StoreChunkAddress(uint index, CInfo info) {
    uint word = index * 5;
    _ChunkAddressDict[word] = info.address;
    _ChunkAddressDict[word + 1] = info.offset;
    _ChunkAddressDict[word + 2] = asuint(info.CCoord.x);
    _ChunkAddressDict[word + 3] = asuint(info.CCoord.y);
    _ChunkAddressDict[word + 4] = asuint(info.CCoord.z);
}

#endif
