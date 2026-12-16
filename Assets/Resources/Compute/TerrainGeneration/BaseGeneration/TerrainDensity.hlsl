#ifndef TERRAIN_DENSITY_INCLUDED
#define TERRAIN_DENSITY_INCLUDED

#include "Assets/Resources/Compute/Utility/PerlinNoiseSampler.hlsl"

float densityDistanceBand;
static const float DensityEpsilon = 0.0001;

// Density terms use x for the value and yzw for its grid-space gradient.
float4 SampleDensityNoise(float3 id, uint samplerIndex, bool useDistanceBand = true) {
    if (!useDistanceBand)
        return float4(GetRawNoise(id, samplerIndex, sOffset), 0, 0, 0);
    if (densityDistanceBand > 0)
        return GetRawNoise3DGradient(id, samplerIndex);
    return float4(GetRawNoise((int3)id, samplerIndex), 0, 0, 0);
}

float4 MapDensityNoise(float4 raw, uint samplerIndex, bool useDistanceBand = true) {
    if (useDistanceBand && densityDistanceBand > 0)
        raw.yzw *= interpolateDerivative(raw.x, samplerIndex);
    raw.x = interpolateValue(raw.x, samplerIndex);
    return raw;
}

float4 DensityPower(float4 magnitude, float4 exponent, bool useDistanceBand = true) {
    float value = pow(magnitude.x, exponent.x);
    float3 gradient = 0;
    if (useDistanceBand && densityDistanceBand > 0 && magnitude.x > 0) {
        float safeMagnitude = max(magnitude.x, 0.000001);
        gradient = value * (log(safeMagnitude) * exponent.yzw
                            + (exponent.x / safeMagnitude) * magnitude.yzw);
    }
    return float4(value, gradient);
}

float4 CenterDensityNoise(float4 noise, float4 center, bool useDistanceBand = true) {
    float sample = saturate(noise.x);
    bool aboveCenter = sample > center.x;
    float width = max(aboveCenter ? 1 - center.x : center.x, DensityEpsilon);
    float t = aboveCenter ? (1 - sample) / width : sample / width;
    t = saturate(t);
    float3 gradient = 0;
    float3 exponentGradient = 0;
    if (useDistanceBand && densityDistanceBand > 0) {
        float3 sampleGradient = noise.x > 0 && noise.x < 1 ? noise.yzw : 0;
        float3 tGradient = aboveCenter ? (-sampleGradient + t * center.yzw) / width
                                       : (sampleGradient - t * center.yzw) / width;
        gradient = 6 * t * (1 - t) * tGradient;
        exponentGradient = -6 * sign(2 * center.x - 1) * center.yzw;
    }
    return DensityPower(float4(t * t * (3 - 2 * t), gradient),
        float4(lerp(4.0, 1.0, abs(center.x * 2 - 1)), exponentGradient), useDistanceBand);
}

float4 CaveDensity(float3 id, float4 frequency, float4 size, float4 shape,
    uint coarseSampler, uint fineSampler, bool useDistanceBand = true) {
    float4 coarse = MapDensityNoise(SampleDensityNoise(id, coarseSampler, useDistanceBand), coarseSampler, useDistanceBand);
    float4 fine = MapDensityNoise(SampleDensityNoise(id, fineSampler, useDistanceBand), fineSampler, useDistanceBand);
    coarse = CenterDensityNoise(coarse, shape, useDistanceBand);
    fine = CenterDensityNoise(fine, shape, useDistanceBand);
    float4 blend = lerp(fine, coarse, size.x);
    if (useDistanceBand && densityDistanceBand > 0)
        blend.yzw += (coarse.x - fine.x) * size.yzw;

    float caveSpace = 1 - blend.x;
    return DensityPower(float4(abs(caveSpace), -sign(caveSpace) * blend.yzw), frequency, useDistanceBand);
}

float4 ColumnDensityTerm(float3 sample) {
    return float4(sample.x, sample.y, 0, sample.z);
}

float TerrainDensity(float4 cave, float4 terrain, float4 squash, float4 atmosphere,
    float actualHeight, float iso, float atmosphereStrength, bool useDistanceBand = true) {
    float depth = terrain.x - actualHeight;
    float width = squash.x + DensityEpsilon;
    float terrainRamp = saturate(depth / width);

    float altitude = max(-depth, 0);
    float atmosphereFactor = exp(-altitude * atmosphere.x * atmosphereStrength);
    float surfaceDensity = terrainRamp * (1 - iso) + atmosphereFactor * iso;
    float3 depthGradient = terrain.yzw - float3(0, 1, 0);
    if (altitude > 0) {
        float atmosphericDensity = min(surfaceDensity, cave.x * surfaceDensity);
        if (!useDistanceBand || densityDistanceBand <= 0)
            return atmosphericDensity;

        // Match the solid-side density scale across a voxel edge, then return to the atmospheric falloff.
        float distanceAboveSurface = altitude / length(depthGradient);
        float bandDensity = saturate(iso - 0.5 * distanceAboveSurface / densityDistanceBand);
        float atmosphereBlend = smoothstep(1.0, 2.0, distanceAboveSurface);
        return lerp(min(bandDensity, cave.x), atmosphericDensity, atmosphereBlend);
    }

    // A voxel is solid where both fields reach iso. Caves can carve holes
    // without pulling the surrounding heightmap surface down.
    float density = min(surfaceDensity, cave.x);
    if (!useDistanceBand || densityDistanceBand <= 0 || density < iso)
        return density;

    float3 surfaceGradient = 0;
    if (terrainRamp > 0 && terrainRamp < 1)
        surfaceGradient = (depthGradient - terrainRamp * squash.yzw) * ((1 - iso) / width);

    float surfaceDistance = (surfaceDensity - iso) / max(length(surfaceGradient), 0.001);
    float caveDistance = (cave.x - iso) / max(length(cave.yzw), 0.001);
    float distance = min(surfaceDistance, caveDistance);
    return saturate(iso + 0.5 * distance / densityDistanceBand);
}

#endif
