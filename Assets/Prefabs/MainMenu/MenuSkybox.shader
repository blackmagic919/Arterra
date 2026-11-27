Shader "Arterra/MenuSkybox" {
    Properties {
        _MainTex("Panorama", 2D) = "grey" {}
        _MapX("Mapping X", Vector) = (1,0,0,0)
        _MapY("Mapping Y", Vector) = (0,1,0,0)
        _MapZ("Mapping Z", Vector) = (0,0,1,0)
        _Exposure("Exposure", Float) = 1
    }
    SubShader {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MapX, _MapY, _MapZ;
                float _Exposure;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };
            Varyings Vert(Attributes input) {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                // The skybox cube is centered on the camera by Unity.
                output.direction = input.positionOS.xyz;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target {
                // Match Blender's world-coordinate basis through FBX's handedness conversion.
                float4 direction = float4(-input.direction.x, -input.direction.z, input.direction.y, 1);
                float3 mapped = normalize(float3(dot(_MapX, direction), dot(_MapY, direction), dot(_MapZ, direction)));
                float2 uv = float2(.5 - atan2(mapped.y, mapped.x) / (2 * PI), .5 + asin(clamp(mapped.z, -1, 1)) / PI);
                return half4(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb * _Exposure, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
