// Two-pass box blur shader created for URP 12 and Unity 2021.2
// Made by Alexander Ameye 
// https://alexanderameye.github.io/

Shader "Hidden/Fog"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white"
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Opaque" "RenderPipeline" = "UniversalPipeline"
        }
        ZWrite Off
        
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        #include "Assets/Resources/Compute/Atmosphere/TextureInterpHelper.hlsl"

        struct Attributes
        {
            uint vertexID : SV_VertexID;
        };
//
        struct v2f
        {
            float4 positionHCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        TEXTURE2D_X(_BlitTexture);
        StructuredBuffer<ScatterData> _OpticalInfo;
#if defined(INTERPOLATE_FOG_LAYERS)
        Texture2D<float> _FogDepth;
#else
        Texture2D<float> _CameraDepthTexture;
        StructuredBuffer<ScatterData> _RemainderScatter;
#endif
        float _GroundExtinctionMultiplier;

        v2f vert(Attributes IN)
        {
            v2f OUT;
            float2 positionUV = float2((IN.vertexID << 1) & 2, IN.vertexID & 2);
            OUT.positionHCS = float4(positionUV * 2.0 - 1.0, 0.0, 1.0);
            OUT.uv = positionUV;
#if UNITY_UV_STARTS_AT_TOP
            OUT.uv.y = 1.0 - OUT.uv.y;
#endif

            return OUT;
        }
        ENDHLSL

        Pass
        {
            Name "Fog"

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local_fragment _ INTERPOLATE_FOG_LAYERS

            half4 frag(v2f IN) : SV_TARGET
            {
                half4 originalColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, IN.uv);
                uint2 pixel = (uint2)IN.positionHCS.xy;
                float2 uv = GetAtmospherePixelUV(pixel);
#if defined(INTERPOLATE_FOG_LAYERS)
                float rawDepth = _FogDepth.Load(int3(pixel, 0));
#else
                float rawDepth = _CameraDepthTexture.Load(int3(pixel, 0));
#endif
                float rayLength = GetAtmosphereRayLength(rawDepth, GetViewVectorWS(uv));
                if(rayLength <= 0.0f) return originalColor;

                uint layer = GetScatterLayer(rayLength);
#if defined(INTERPOLATE_FOG_LAYERS)
                // Approximate the final segment from the two cumulative samples bracketing this depth.
                uint upper = min(layer + 1u, _NumInScatterPoints - 1u);
                float start = GetScatterDistance(layer);
                float t = saturate((rayLength - start) / max(GetScatterDistance(upper) - start, 1e-6f));
                ScatterData scatter = (ScatterData)0;
#else
                uint upper = layer;
                ScatterData scatter = _RemainderScatter[GetRemainderIndex(pixel)];
#endif
                if(upper > 0u) {
                    Influences2D blend = GetLookupBlend(uv);
                    [unroll]for(uint i = 0u; i < 4u; i++) {
                        if(blend.corner[i] == 0.0f) continue;

                        uint2 sampleCoord = blend.origin + uint2(i & 1u, i >> 1);
                        ScatterData cached = _OpticalInfo[GetTextureIndex(sampleCoord, layer)];
#if defined(INTERPOLATE_FOG_LAYERS)
                        ScatterData nextSample = _OpticalInfo[GetTextureIndex(sampleCoord, upper)];
                        cached.inScatteredLight = lerp(cached.inScatteredLight, nextSample.inScatteredLight, t);
                        cached.extinction = lerp(cached.extinction, nextSample.extinction, t);
#endif
                        scatter.inScatteredLight += cached.inScatteredLight * blend.corner[i];
                        scatter.extinction += cached.extinction * blend.corner[i];
                    }
                }
                
                float3 backgroundTransmittance = exp(-scatter.extinction * _GroundExtinctionMultiplier);
                return half4(scatter.inScatteredLight + originalColor.xyz * backgroundTransmittance, 0);
            }
            ENDHLSL
        }

    }
}
