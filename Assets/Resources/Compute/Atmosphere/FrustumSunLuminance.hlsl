#ifndef FRUSTUM_SUN_LUMINANCE_INCLUDED
#define FRUSTUM_SUN_LUMINANCE_INCLUDED

#include "Assets/Resources/Compute/Atmosphere/FrustumLightSpace.hlsl"

Texture3D<float4> _SunLuminance;
float3 _SunLuminanceUVScale;
float3 _SunLuminanceUVMin;
float3 _SunLuminanceUVMax;

float3 SampleFrustumSunLuminanceAtWS(float3 worldPos) {
    float3 fsPos = WSPosToFSPos(worldPos);
    fsPos.z += 0.5f; // Frustum depth is a layer index. Sample that layer at its texel center.
    // Clamp to the baked texel centers, excluding any capacity reserved for growth.
    float3 uv = clamp(fsPos * _SunLuminanceUVScale, _SunLuminanceUVMin, _SunLuminanceUVMax);
    return _SunLuminance.SampleLevel(sampler_LinearClamp, uv, 0).rgb;
}

#endif
