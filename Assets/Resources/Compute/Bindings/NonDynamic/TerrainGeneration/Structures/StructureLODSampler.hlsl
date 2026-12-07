#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURELODSAMPLER_NON_DYNAMIC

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
