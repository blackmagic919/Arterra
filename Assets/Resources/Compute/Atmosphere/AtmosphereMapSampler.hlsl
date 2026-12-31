#ifndef ATMOSPHERE_MAP_SAMPLER_INCLUDED
#define ATMOSPHERE_MAP_SAMPLER_INCLUDED

#include "Assets/Resources/Compute/MapData/WSDensitySampler.hlsl"
#if defined(NO_EDITORLIGHTING)
#include "Assets/Resources/Compute/MapData/WSLightSampler.hlsl"
#endif

struct AtmosphereMapCell {
    uint address;
    uint baseIndex;
    uint3 cornerStrides;
    Influences blend;
};

bool GetAtmosphereMapCell(float3 positionWS, out AtmosphereMapCell cell) {
    cell = (AtmosphereMapCell)0;
    float3 grid = positionWS / WorldLerpScale;
    float invSize = rcp((float)WorldMapChunkSize);
    int3 chunkCoord = (int3)round(grid / WorldMapChunkSize);

    int hashSize = (int)ChunkMapNumChunksPerAxis;
    int3 remainder = chunkCoord % hashSize;
    uint3 wrappedChunk = (uint3)(remainder + (remainder < 0 ? hashSize : 0));
    CInfo chunk = LoadChunkAddress(indexFromCoordManual(wrappedChunk, ChunkMapNumChunksPerAxis));
    if (!Contains(chunk, chunkCoord)) return false;

    float3 shiftedGrid = grid + (WorldMapChunkSize / 2u);
    float3 local = shiftedGrid - floor(shiftedGrid * invSize) * WorldMapChunkSize;
    // Keep the wrapped coordinate in the chunk even when it rounds to the edge.
    local -= local >= WorldMapChunkSize ? WorldMapChunkSize : 0.0f;
    local += local < 0.0f ? WorldMapChunkSize : 0.0f;

    float3 mapPosition = local / (chunk.offset & 0xFFu);
    mapPosition += float3((chunk.offset >> 24) & 0xFFu, (chunk.offset >> 16) & 0xFFu, (chunk.offset >> 8) & 0xFFu);
    cell.blend = GetBlendInfo(mapPosition);
    uint edge = WorldMapChunkSize - 1u;
    uint3 lower = min(cell.blend.origin, edge);
    uint3 upper = min(cell.blend.origin + 1u, edge);
    cell.address = chunk.address;
    cell.baseIndex = indexFromCoordManual(lower, WorldMapChunkSize);
    cell.cornerStrides = (upper - lower) * uint3(WorldMapChunkSize * WorldMapChunkSize, WorldMapChunkSize, 1u);
    return true;
}

uint GetAtmosphereCornerIndex(AtmosphereMapCell cell, uint corner) {
    return cell.baseIndex + ((corner & 1u) != 0 ? cell.cornerStrides.x : 0u)
        + ((corner & 2u) != 0 ? cell.cornerStrides.y : 0u)
        + ((corner & 4u) != 0 ? cell.cornerStrides.z : 0u);
}

OpticalInfo SampleAtmosphereMap(float3 positionWS, out uint packedLight) {
    packedLight = 0u;
    OpticalInfo optical = (OpticalInfo)0;
    AtmosphereMapCell cell;
    if (!GetAtmosphereMapCell(positionWS, cell)) return optical;

    #if defined(NO_EDITORLIGHTING)
    float4 light = 0.0f;
    #endif
    [unroll] for (uint i = 0u; i < 8u; i++) {
        uint index = GetAtmosphereCornerIndex(cell, i);
        uint data = ReadDensityWord(cell.address, index);
        float weight = cell.blend.corner[i];
        AtmosphericData material = _MatAtmosphericData[(data >> 16u) & 0x7FFFu];
        float weightedDensity = (data & 0xFFu) * weight;
        optical.opticalDensity += weightedDensity;
        optical.scatterCoeffs = mad(material.inScatterCoeffs, weightedDensity, optical.scatterCoeffs);
        optical.extinctionCoeff = mad(material.inScatterCoeffs + material.absorptionCoeffs, weightedDensity, optical.extinctionCoeff);

        #if defined(NO_EDITORLIGHTING)
        // Baked light uses the same chunk address and voxel index as the density map.
        uint lightWord = ReadBakedLightWord(cell.address, BakedLightChunkLMOffset + index / 2u);
        uint rawLight = (lightWord >> ((index % 2u) * 16u)) & 0xFFFFu;
        light.x = mad((rawLight & 0x1Fu), weight, light.x);
        light.y = mad(((rawLight >> 5u) & 0x1Fu), weight, light.y);
        light.z = mad(((rawLight >> 10u) & 0x1Fu), weight, light.z);
        light.w = mad(((rawLight >> 15u) & 0x1u), weight, light.w);
        #endif
    }

    #if defined(NO_EDITORLIGHTING)
    light.xyz = light.xyz / 31.0f;
    light.xyz *= 1023.0f;
    light.w *= 3.0f;
    packedLight = ((uint)round(light.w) << 30u) |
                  ((uint)round(light.z) << 20u) |
                  ((uint)round(light.y) << 10u) |
                  (uint)round(light.x);
    #endif
    return optical;
}

#endif
