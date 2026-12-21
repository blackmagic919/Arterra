#ifndef ARTERRA_TERRAINGENERATION_BASEGENERATION_MAPCOMPRESSOR_BINDINGS
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_MAPCOMPRESSOR_BINDINGS

struct mapData{
    uint density;
    uint viscosity;
    uint material;
};

RWStructuredBuffer<uint> SharedScratch;

mapData LoadRawData(uint index) {
    uint word = index * 3;
    mapData value;
    value.density = SharedScratch[word];
    value.viscosity = SharedScratch[word + 1];
    value.material = SharedScratch[word + 2];
    return value;
}

void StoreChunkData(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

#endif
