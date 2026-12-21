#ifndef ARTERRA_BAKEDLIGHTCHUNKADDRESS_INCLUDED
#define ARTERRA_BAKEDLIGHTCHUNKADDRESS_INCLUDED

#include "Assets/Resources/Compute/MapData/CCoordHash.hlsl"

StructuredBuffer<uint> BakedLightChunkAddressDict;

CInfo LoadBakedLightChunkAddress(uint index) {
    uint word = index * 5;
    CInfo info;
    info.address = BakedLightChunkAddressDict[word];
    info.offset = BakedLightChunkAddressDict[word + 1];
    info.CCoord = asint(uint3(BakedLightChunkAddressDict[word + 2], BakedLightChunkAddressDict[word + 3], BakedLightChunkAddressDict[word + 4]));
    return info;
}

#endif
