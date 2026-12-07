#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/Registry/FoliageQuads.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_REGISTRY_FOLIAGEQUADS_DYNAMIC)
#define ARTERRA_GEOSHADER_REGISTRY_FOLIAGEQUADS_DYNAMIC

StructuredBuffer<uint> SubChunkInfo;
RWStructuredBuffer<uint> Counters;
RWStructuredBuffer<DrawTriangle> DrawTriangles;

void InterlockedAddCountersWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(Counters[index], value, original);
}

uint LoadCounters(uint index) {
    return Counters[index];
}

void StoreDrawTriangles(uint index, DrawTriangle value) {
    DrawTriangles[index] = value;
}

uint bSTART_sChunkI;

uint GetDetailLevel(uint index) {
    return SubChunkInfo[bSTART_sChunkI + index];
}

#endif
