#ifndef ARTERRA_TERRAINGENERATION_BASEGENERATION_TRANSCRIBESURFACEMAP_INCLUDED
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_TRANSCRIBESURFACEMAP_INCLUDED

StructuredBuffer<uint> SurfaceMap;
RWStructuredBuffer<uint> _MemoryBuffer;

void CopySurface(uint sourceIndex, uint destinationIndex) {
    const uint stride = 11;
    [unroll]
    for (uint i = 0; i < stride; i++)
        _MemoryBuffer[destinationIndex * stride + i] = SurfaceMap[sourceIndex * stride + i];
}

#endif
