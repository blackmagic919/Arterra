#include "Assets/Resources/Compute/Utility/GetIndex.hlsl"
#include "Assets/Resources/Compute/Utility/BlendHelper.hlsl"

struct ScatterData {
    float3 inScatteredLight;
    float3 extinction;
};

uint SampleTextureWidth;
uint SampleTextureHeight;
uint _NumInScatterPoints;
StructuredBuffer<float> _InScatterDistances;
// Concentration, exp(concentration) - 1, and reciprocal concentration.
float4 _InScatterDistribution;
float _AtmosphereRadius;
float4 _AtmospherePixelSize;

uint GetTextureIndex(uint2 sampleCoord, uint depth) {
    return indexFromCoordIrregular(sampleCoord.x, sampleCoord.y, depth, SampleTextureHeight, _NumInScatterPoints);
}

Influences2D GetLookupBlend(float2 uv) {
    return GetBlendInfo(saturate(uv) * uint2(SampleTextureWidth - 1u, SampleTextureHeight - 1u));
}

float GetScatterDistance(uint layer) {
    return _InScatterDistances[layer];
}

uint GetScatterLayer(float rayLength) {
    if(_NumInScatterPoints <= 1u) return 0u;
    if(rayLength >= _AtmosphereRadius)
        return _NumInScatterPoints - 1u;

    float progress = saturate(rayLength / max(_AtmosphereRadius, 1e-6f));
    if(_InScatterDistribution.x > 0.0f) {
        float x = progress * _InScatterDistribution.y;
        // log(1 + x) loses precision near zero, including at the nearest layers.
        float logValue = x < 0.01f ? x * (1.0f + x * (-0.5f + x * (1.0f / 3.0f - x / 4.0f))) : log(1.0f + x);
        progress = logValue * _InScatterDistribution.z;
    }
    uint last = _NumInScatterPoints - 1u;
    uint layer = (uint)clamp(floor(progress * (float)last), 0.0f, (float)last);
    // Correct inverse-mapping roundoff using the exact boundaries shared with the bake.
    if(layer < last && rayLength >= GetScatterDistance(layer + 1u)) layer++;
    if(layer > 0u && rayLength < GetScatterDistance(layer)) layer--;
    return layer;
}

float3 GetViewVectorWS(float2 uv) {
    float3 viewVector = mul(unity_CameraInvProjection, float4(uv * 2.0f - 1.0f, 0.0f, -1.0f)).xyz;
    return mul(unity_CameraToWorld, float4(viewVector, 0.0f)).xyz;
}

float2 GetAtmospherePixelUV(uint2 pixel) {
    return (float2(pixel) + 0.5f) * _AtmospherePixelSize.zw;
}

uint GetRemainderIndex(uint2 pixel) {
    return pixel.y * (uint)_AtmospherePixelSize.x + pixel.x;
}

float GetAtmosphereRayLength(float rawDepth, float3 viewVector) {
    return clamp(LinearEyeDepth(rawDepth, _ZBufferParams) * length(viewVector), 0.0f, _AtmosphereRadius);
}
