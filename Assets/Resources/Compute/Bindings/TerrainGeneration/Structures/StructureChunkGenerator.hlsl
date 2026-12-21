#ifndef ARTERRA_STRUCTURE_CHUNK_GENERATOR_BINDINGS
#define ARTERRA_STRUCTURE_CHUNK_GENERATOR_BINDINGS

struct mapData{
    uint density;
    uint viscosity;
    uint material;
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddPlacementCount(uint index, out uint original) {
    InterlockedAdd(SharedScratch[index], 1, original);
}

uint LoadPlacementCount(uint index) {
    return SharedScratch[index];
}

void StoreMapPlacement(uint index, structureData value) {
    uint word = index * 4;
    SharedScratch[word] = asuint(value.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structurePos.z);
    SharedScratch[word + 3] = value.meta;
}

structureData LoadMapPlacement(uint index) {
    uint word = index * 4;
    structureData value;
    value.structurePos = asfloat(uint3(SharedScratch[word], SharedScratch[word + 1], SharedScratch[word + 2]));
    value.meta = SharedScratch[word + 3];
    return value;
}

mapData LoadPlacementMapData(uint index) {
    uint word = index * 3;
    mapData value;
    value.density = SharedScratch[word];
    value.viscosity = SharedScratch[word + 1];
    value.material = SharedScratch[word + 2];
    return value;
}

void StorePlacementMapData(uint index, mapData value) {
    uint word = index * 3;
    SharedScratch[word] = value.density;
    SharedScratch[word + 1] = value.viscosity;
    SharedScratch[word + 2] = value.material;
}

void MergeMapData(uint index, uint density, uint viscosity, uint material) {
    uint word = index * 3;
    InterlockedMax(SharedScratch[word], density);
    InterlockedMax(SharedScratch[word + 1], viscosity);
    InterlockedMax(SharedScratch[word + 2], material);
}


StructuredBuffer<uint> _MemoryBuffer;

structureData LoadStructurePoint(uint index) {
    uint word = index * 4;
    structureData value;
    value.structurePos = asfloat(uint3(_MemoryBuffer[word], _MemoryBuffer[word + 1], _MemoryBuffer[word + 2]));
    value.meta = _MemoryBuffer[word + 3];
    return value;
}

#endif
