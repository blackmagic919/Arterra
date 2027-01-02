#ifndef JIGSAW_ANCHOR_BIOME
#define JIGSAW_ANCHOR_BIOME

#include "Assets/Resources/Compute/TerrainGeneration/Structures/BiomeGenerator.hlsl"

// Keep these values in sync with Generator.AnchorBiomeLookup.
static const uint ANCHOR_BIOME_NO_SYSTEMS = 0u;
static const uint ANCHOR_BIOME_SINGLE = 1u;

// Lookup mode for cave, sky, and sea, respectively.
uint3 anchorBiomeLookup;

int SampleAnchorBiome(float3 position, out float heightFactor) {
    float rawErosion = GetRawNoise2D(position.xz, erosionSampler);
    float2x2 warpJacobian;
    float2 warpOffset = GetDomainWarpOffset2D(position.xz, majorWarpSampler, minorWarpSampler, warpJacobian);
    float erosionNoise = interpolateValue(rawErosion, erosionSampler);
    float3 terrainSample = GetErodedNoise2DGradient(position.xz, erosionNoise, warpOffset, warpJacobian, continentalSampler);
    float terrainHeight = terrainSample.x * maxTerrainHeight + heightOffset;
    float actualHeight = position.y + sOffset.y;
    float groundHeight = actualHeight - terrainHeight;
    heightFactor = SurfaceDepthFactor(groundHeight);
    float surfaceBase = 0;
    bool haveSurfaceBase = false;

    // Use the same surface and seafloor rules as SampleBiome.
    [branch]
    if (groundHeight >= SurfaceInfluenceMinimum) {
        float rawInfluence = GetRawNoise2D(position.xz, InfHeightSampler);
        float infMax = maxInfluenceHeight * interpolateValue(rawInfluence, InfHeightSampler);
        if (groundHeight > 0.0f)
            heightFactor = groundHeight / infMax;

        [branch]
        if (groundHeight <= infMax) {
            float rawSquash = GetRawNoise2D(position.xz, squashSampler);
            float squashNoise = interpolateValue(rawSquash, squashSampler) * squashHeight;
            surfaceBase = terrainHeight - squashNoise;
            haveSurfaceBase = true;
            float surfData[6];
            surfData[0] = terrainSample.x;
            surfData[1] = rawErosion;
            surfData[2] = rawSquash;
            surfData[3] = rawInfluence;
            surfData[4] = SlopeToSteepness(length(terrainSample.yz) * abs(maxTerrainHeight));
            surfData[5] = GetRawNoise2D(position.xz, atmosphereSampler);
            int offset = surfaceBase > waterHeight ? _BSurfaceStart : _BSeafloorStart;
            int biome = GetBiome(surfData, offset);
            if (biome != _BIgnoreBiome)
                return biome;
        }
    }

    int offset = _BCaveStart;
    uint lookup = anchorBiomeLookup.x;
    if (groundHeight > 0.0f) {
        offset = _BSkyStart;
        lookup = anchorBiomeLookup.y;
    }
    if (actualHeight < waterHeight) {
        if (!haveSurfaceBase) {
            float rawSquash = GetRawNoise2D(position.xz, squashSampler);
            float squashNoise = interpolateValue(rawSquash, squashSampler) * squashHeight;
            surfaceBase = terrainHeight - squashNoise;
        }
        if (actualHeight > surfaceBase) {
            offset = _BSeaStart;
            lookup = anchorBiomeLookup.z;
        }
    }

    if (lookup == ANCHOR_BIOME_NO_SYSTEMS)
        return -1;
    // With one catalogue entry all leaves and the root fallback have the same biome ID.
    if (lookup == ANCHOR_BIOME_SINGLE)
        return abs(_BiomeCaveTree[offset].biome) - 1;

    float mapData[4];
    mapData[0] = GetRawNoise(position, caveFreqSampler);
    mapData[1] = GetRawNoise(position, caveSizeSampler);
    mapData[2] = GetRawNoise(position, caveShapeSampler);
    mapData[3] = GetBiomeHeight(actualHeight, terrainHeight, waterHeight, heightSFalloff);
    return GetBiome(mapData, offset);
}

#endif
