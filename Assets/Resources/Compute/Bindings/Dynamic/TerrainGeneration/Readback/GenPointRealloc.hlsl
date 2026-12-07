#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Readback/GenPointRealloc.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_GEN_POINT_REALLOC_DYNAMIC)
#define ARTERRA_GEN_POINT_REALLOC_DYNAMIC

StructuredBuffer<GenPoint> _SourceMemory;
RWStructuredBuffer<GenPoint> _DestMemory;

GenPoint LoadGenPoint(uint index) {
    return _SourceMemory[index];
}

void StoreGenPoint(uint index, GenPoint value) {
    _DestMemory[index] = value;
}

#endif
