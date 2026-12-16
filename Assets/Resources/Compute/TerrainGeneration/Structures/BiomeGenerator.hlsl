#include "Assets/Resources/Compute/TerrainGeneration/BaseGeneration/SurfaceData.hlsl"
#include "Assets/Resources/Compute/Utility/PerlinNoiseSampler.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/SurfaceChunk/SurfBiomeSampler.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/BaseGeneration/CaveBiomeSampler.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructIDSettings.hlsl"

int _BSeafloorStart;
int _BSurfaceStart;
int _BCaveStart;
int _BSkyStart;
int _BSeaStart;
int _BIgnoreBiome;

int SampleBiome(float3 position, out float heightFactor)
{
    float rawErosion = GetRawNoise2D(position.xz, erosionSampler);
    float rawSquash = GetRawNoise2D(position.xz, squashSampler);
    float2x2 warpJacobian;
    float2 warpOffset = GetDomainWarpOffset2D(position.xz, majorWarpSampler, minorWarpSampler, warpJacobian);
    float erosionNoise = interpolateValue(rawErosion, erosionSampler);
    float2 terrainSample = GetErodedNoise2D(position.xz, erosionNoise, warpOffset, warpJacobian, continentalSampler);
    float squashNoise = interpolateValue(rawSquash, squashSampler) * squashHeight;
    float terrainHeight = terrainSample.x * maxTerrainHeight + heightOffset;
    float actualHeight = position.y + sOffset.y;
    float groundHeight = actualHeight - terrainHeight;
    float surfaceBase = terrainHeight - squashNoise;
    heightFactor = groundHeight / SurfaceInfluenceMinimum;

    [branch]
    if (groundHeight >= SurfaceInfluenceMinimum) {
        float rawInfluence = GetRawNoise2D(position.xz, InfHeightSampler);
        float infMax = maxInfluenceHeight * interpolateValue(rawInfluence, InfHeightSampler);
        if (groundHeight > 0.0f)
            heightFactor = groundHeight / infMax;

        [branch]
        if (groundHeight <= infMax) {
            float surfData[6];
            surfData[0] = terrainSample.x;
            surfData[1] = rawErosion;
            surfData[2] = rawSquash;
            surfData[3] = rawInfluence;
            surfData[4] = SlopeToSteepness(terrainSample.y * abs(maxTerrainHeight));
            surfData[5] = GetRawNoise2D(position.xz, atmosphereSampler);
            int offset = surfaceBase > waterHeight ? _BSurfaceStart : _BSeafloorStart;
            int surfaceBiome = GetBiome(surfData, offset);
            if (surfaceBiome != _BIgnoreBiome)
                return surfaceBiome;
        }
    }

    float mapData[4];
    mapData[0] = GetRawNoise(position, caveFreqSampler);
    mapData[1] = GetRawNoise(position, caveSizeSampler);
    mapData[2] = GetRawNoise(position, caveShapeSampler);
    mapData[3] = 1.0f - exp(-abs(groundHeight)/heightSFalloff);

    int offset = _BCaveStart;
    if (groundHeight > 0)
        offset = _BSkyStart;
    if (actualHeight > surfaceBase && actualHeight < waterHeight)
        offset = _BSeaStart;
    return GetBiome(mapData, offset);
}

int SampleBiome(float3 position) {
    float heightFactor;
    return SampleBiome(position, heightFactor);
}
