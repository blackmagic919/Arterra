#ifndef ARTERRA_SURFACE_BINDINGS
#define ARTERRA_SURFACE_BINDINGS
#include "Assets/Resources/Compute/TerrainGeneration/BaseGeneration/SurfaceData.hlsl"

static const uint SurfaceWords = 11;

StructuredBuffer<uint> _SurfMemoryBuffer;
RWStructuredBuffer<uint> surfMap;

surfData LoadSurface(uint index) {
    uint word = index * SurfaceWords;
    surfData data;
    data.biome = asint(_SurfMemoryBuffer[word + 0]);
    data.terrain = asfloat(_SurfMemoryBuffer[word + 1]);
    data.squash = asfloat(_SurfMemoryBuffer[word + 2]);
    data.atmosphere = asfloat(_SurfMemoryBuffer[word + 3]);
    data.InfMax = asfloat(_SurfMemoryBuffer[word + 4]);
    data.terrainGradientX = asfloat(_SurfMemoryBuffer[word + 5]);
    data.terrainGradientZ = asfloat(_SurfMemoryBuffer[word + 6]);
    data.squashGradientX = asfloat(_SurfMemoryBuffer[word + 7]);
    data.squashGradientZ = asfloat(_SurfMemoryBuffer[word + 8]);
    data.atmosphereGradientX = asfloat(_SurfMemoryBuffer[word + 9]);
    data.atmosphereGradientZ = asfloat(_SurfMemoryBuffer[word + 10]);
    return data;
}

void StoreSurface(uint index, surfData data) {
    uint word = index * SurfaceWords;
    surfMap[word + 0] = asuint(data.biome);
    surfMap[word + 1] = asuint(data.terrain);
    surfMap[word + 2] = asuint(data.squash);
    surfMap[word + 3] = asuint(data.atmosphere);
    surfMap[word + 4] = asuint(data.InfMax);
    surfMap[word + 5] = asuint(data.terrainGradientX);
    surfMap[word + 6] = asuint(data.terrainGradientZ);
    surfMap[word + 7] = asuint(data.squashGradientX);
    surfMap[word + 8] = asuint(data.squashGradientZ);
    surfMap[word + 9] = asuint(data.atmosphereGradientX);
    surfMap[word + 10] = asuint(data.atmosphereGradientZ);
}
#endif
