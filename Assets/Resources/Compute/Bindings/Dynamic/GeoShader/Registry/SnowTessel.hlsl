#include "Assets/Resources/Compute/Bindings/NonDynamic/GeoShader/Registry/SnowTessel.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEOSHADER_REGISTRY_SNOWTESSEL_DYNAMIC)
#define ARTERRA_GEOSHADER_REGISTRY_SNOWTESSEL_DYNAMIC

StructuredBuffer<uint> SubChunkInfo;
RWStructuredBuffer<uint> Counters;
RWStructuredBuffer<PackedTriangle> DrawTriangles;

void InterlockedAddCountersWithOriginal(uint index, uint value, out uint original) {
    InterlockedAdd(Counters[index], value, original);
}

uint LoadCounters(uint index) {
    return Counters[index];
}

void StoreDrawTriangles(uint index, PackedTriangle value) {
    DrawTriangles[index] = value;
}

uint bSTART_sChunkI;

uint GetDetailLevel(uint index) {
    return SubChunkInfo[bSTART_sChunkI + index];
}

#endif
