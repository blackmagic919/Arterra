#ifndef ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_BINDINGS
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_BINDINGS

struct structurePoint{
    int3 position;
    uint LoD;
    //Padding to keep same stride as terrain checks
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

void StoreStructures(uint index, structurePoint value) {
    uint word = index * 4;
    SharedScratch[word] = asuint(value.position.x);
    SharedScratch[word + 1] = asuint(value.position.y);
    SharedScratch[word + 2] = asuint(value.position.z);
    SharedScratch[word + 3] = value.LoD;
}

#endif
