#ifndef ARTERRA_TERRAINGENERATION_BASEGENERATION_CHUNKDATAGEN_INCLUDED
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_CHUNKDATAGEN_INCLUDED

RWStructuredBuffer<uint> BaseMap;

void StoreBaseMap(uint index, uint3 value) {
    uint word = index * 3;
    BaseMap[word] = value.x;
    BaseMap[word + 1] = value.y;
    BaseMap[word + 2] = value.z;
}

#endif
