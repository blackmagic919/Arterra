#ifndef ARTERRA_CHUNKADDRESS_INCLUDED
#define ARTERRA_CHUNKADDRESS_INCLUDED

#include "Assets/Resources/Compute/MapData/CCoordHash.hlsl"

StructuredBuffer<uint> _ChunkAddressDict;

CInfo LoadChunkAddress(uint index) {
    uint word = index * 5;
    CInfo info;
    info.address = _ChunkAddressDict[word];
    info.offset = _ChunkAddressDict[word + 1];
    info.CCoord = asint(uint3(_ChunkAddressDict[word + 2], _ChunkAddressDict[word + 3], _ChunkAddressDict[word + 4]));
    return info;
}

#endif
