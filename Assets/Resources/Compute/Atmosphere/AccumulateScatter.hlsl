#ifndef ATMOSPHERE_ACCUMULATE_SCATTER_INCLUDED
#define ATMOSPHERE_ACCUMULATE_SCATTER_INCLUDED

#include "Assets/Resources/Compute/Atmosphere/TextureInterpHelper.hlsl"
#include "Assets/Resources/Compute/Atmosphere/AtmosphereMapSampler.hlsl"
#include "Assets/Resources/Compute/Atmosphere/FrustumSunLuminance.hlsl"

const static float StaticLightIntensity = 0.01f;

float3 IntegratedTransmittance(float3 opticalDepth) {
    // Average transmittance within a constant-extinction substep. Use its
    // Taylor expansion near zero to avoid cancellation and division by zero.
    bool3 nearZero = abs(opticalDepth) < 0.01f;
    float3 taylor = 1.0f + opticalDepth * (-0.5f + opticalDepth * (1.0f / 6.0f - opticalDepth / 24.0f));
    float3 denominator = nearZero ? 1.0f : opticalDepth;
    float3 integrated = (1.0f - exp(-opticalDepth)) / denominator;
    return nearZero ? taylor : integrated;
}

void AccumulateScatterSegment(
    float3 rayOrigin,
    float3 direction,
    float start,
    float step,
    uint sampleCount,
    float invIsoScale,
    float3 prefixExtinction,
    inout ScatterData scatter
) {
    float opticalStep = step * invIsoScale;
    for(uint i = 0u; i < sampleCount; i++) {
        float3 samplePoint = rayOrigin + direction * (start + (i + 0.5f) * step);
        uint light;
        OpticalInfo opticalInfo = SampleAtmosphereMap(samplePoint, light);
        float3 extinctionStep = opticalInfo.extinctionCoeff * opticalStep;
        float3 viewTransmittance = exp(-(prefixExtinction + scatter.extinction));
        float3 segmentTransmittance = IntegratedTransmittance(extinctionStep);
        float3 sunLight = SampleFrustumSunLuminanceAtWS(samplePoint);

        float3 bakedLight = float3(light & 0x3FFu, (light >> 10) & 0x3FFu, (light >> 20) & 0x3FFu) / 1023.0f;
        float sunVisibility = 1.0f - ((light >> 30) & 0x3u) / 3.0f;
        float3 sunScatter = sunLight * sunVisibility * opticalInfo.scatterCoeffs;
        float3 bakedScatter = bakedLight * StaticLightIntensity * opticalInfo.scatterCoeffs;

        scatter.inScatteredLight += (sunScatter + bakedScatter) * viewTransmittance * segmentTransmittance * opticalStep;
        scatter.extinction += extinctionStep;
    }
}

#endif
