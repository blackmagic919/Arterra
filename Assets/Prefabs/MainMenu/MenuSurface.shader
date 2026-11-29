Shader "Arterra/MenuSurface" {
    Properties {
        [Enum(VertexColor,0,Textured,1,PBR,2)] _SurfaceMode("Surface Mode", Float) = 0
        _BaseArray("Base Color and Opacity", 2DArray) = "" {}
        _NormalArray("Tangent Normals", 2DArray) = "" {}
        _SurfaceArray("Metallic (R), Roughness (G)", 2DArray) = "" {}
        _WindNoise("Wind Noise", 2D) = "gray" {}
        _WindStrength("Wind Strength (metres)", Range(0,0.3)) = 0.10
        _WindScale("Wind Spatial Scale", Float) = 0.15
        _WindSpeed("Wind Speed", Float) = 0.35
        _VertexColorIsSRGB("Vertex Colors Are sRGB", Float) = 0
        _UseSurfaceEmission("Use Exported Emission", Float) = 1
        _Cutoff("Alpha Cutoff", Range(0,1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
    }
    SubShader {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "UniversalMaterialType"="Lit" }
        Cull [_Cull]
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceData.hlsl"
        TEXTURE2D_ARRAY(_BaseArray); SAMPLER(sampler_BaseArray);
        TEXTURE2D_ARRAY(_NormalArray); SAMPLER(sampler_NormalArray);
        TEXTURE2D_ARRAY(_SurfaceArray); SAMPLER(sampler_SurfaceArray);
        TEXTURE2D(_WindNoise); SAMPLER(sampler_WindNoise);
        CBUFFER_START(UnityPerMaterial)
            float _WindStrength, _WindScale, _WindSpeed;
            float _SurfaceMode;
            float _VertexColorIsSRGB;
            float _UseSurfaceEmission;
            float _Cutoff;
            float _Cull;
        CBUFFER_END

        struct Attributes {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float4 color : COLOR;
            float2 uv : TEXCOORD0;
            float2 wind : TEXCOORD1;
            float2 surface : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            half4 tangentWS : TEXCOORD2;
            float2 uv : TEXCOORD3;
            float2 surface : TEXCOORD4;
            half4 color : TEXCOORD5;
            half fog : TEXCOORD6;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };
        float3 WindOffset(float3 positionWS, float weight) {
            if (weight <= 0 || _WindStrength <= 0) return 0;
            float time = _Time.y * _WindSpeed;
            float frame = floor(time);
            float blend = frac(time);
            blend = blend * blend * (3 - 2 * blend);
            float2 uv = positionWS.xz * _WindScale + frame * float2(.173, .237);
            float2 a = SAMPLE_TEXTURE2D_LOD(_WindNoise, sampler_WindNoise, uv, 0).rg;
            float2 b = SAMPLE_TEXTURE2D_LOD(_WindNoise, sampler_WindNoise, uv + float2(.173, .237), 0).rg;
            float2 gust = lerp(a, b, blend) * 2 - 1;
            return float3(gust.x, abs(gust.x) * .04, gust.y * .65) * (_WindStrength * weight);
        }
        Varyings Vert(Attributes input) {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            positionWS += WindOffset(positionWS, input.wind.x);
            VertexPositionInputs position = GetVertexPositionInputs(TransformWorldToObject(positionWS));
            VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
            output.positionCS = position.positionCS;
            output.positionWS = position.positionWS;
            output.normalWS = normal.normalWS;
            output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
            output.uv = input.uv;
            output.surface = input.surface;
            output.color = input.color;
            output.fog = ComputeFogFactor(position.positionCS.z);
            return output;
        }
        half4 BaseColor(Varyings input) {
            if (_SurfaceMode < .5) {
                half3 color = input.color.rgb;
                // FBX vertex colors are exported in linear space; the project may use Gamma.
                #ifdef UNITY_COLORSPACE_GAMMA
                    if (_VertexColorIsSRGB < .5) color = LinearToSRGB(color);
                #else
                    if (_VertexColorIsSRGB > .5) color = SRGBToLinear(color);
                #endif
                return half4(color, 1);
            }
            half4 color = SAMPLE_TEXTURE2D_ARRAY(_BaseArray, sampler_BaseArray, input.uv, round(input.surface.x));
            clip(color.a - _Cutoff);
            return color;
        }
        half4 Frag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            half4 base = BaseColor(input);
            half3 normalWS = normalize(input.normalWS);
            half metallic = 0;
            half roughness = input.color.a;
            if (_SurfaceMode > 1.5) {
                half3 normalTS = normalize(SAMPLE_TEXTURE2D_ARRAY(_NormalArray, sampler_NormalArray, input.uv, round(input.surface.x)).xyz * 2 - 1);
                half3 tangent = normalize(input.tangentWS.xyz);
                half3 bitangent = input.tangentWS.w * cross(normalWS, tangent);
                normalWS = normalize(TransformTangentToWorld(normalTS, half3x3(tangent, bitangent, normalWS)));
                half2 surface = SAMPLE_TEXTURE2D_ARRAY(_SurfaceArray, sampler_SurfaceArray, input.uv, round(input.surface.x)).rg;
                metallic = surface.r;
                roughness = surface.g;
            }
            normalWS *= IS_FRONT_VFACE(face, 1, -1);
            InputData lighting = (InputData)0;
            lighting.positionWS = input.positionWS;
            lighting.positionCS = input.positionCS;
            lighting.normalWS = normalWS;
            lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            lighting.bakedGI = SampleSH(normalWS);
            lighting.vertexLighting = VertexLighting(input.positionWS, normalWS);
            lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            lighting.shadowMask = half4(1, 1, 1, 1);
            SurfaceData surface = (SurfaceData)0;
            surface.albedo = base.rgb;
            surface.metallic = metallic;
            surface.smoothness = 1 - roughness;
            surface.normalTS = half3(0, 0, 1);
            surface.occlusion = 1;
            surface.emission = base.rgb * input.surface.y * _UseSurfaceEmission;
            surface.alpha = 1;
            half4 color = UniversalFragmentPBR(lighting, surface);
            color.rgb = MixFog(color.rgb, input.fog);
            return color;
        }
        half4 DepthFrag(Varyings input) : SV_Target {
            UNITY_SETUP_INSTANCE_ID(input);
            BaseColor(input);
            return 0;
        }
        ENDHLSL
        Pass {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            ENDHLSL
        }
        Pass {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;
            half4 ShadowFrag(Varyings input) : SV_Target {
                if (_SurfaceMode > .5 && _SurfaceMode < 1.5 && input.surface.y > .5) clip(-1);
                return DepthFrag(input);
            }
            Varyings ShadowVert(Attributes input) {
                Varyings output = Vert(input);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 direction = normalize(_LightPosition - output.positionWS);
                #else
                    float3 direction = _LightDirection;
                #endif
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(output.positionWS, normalWS, direction));
                output.positionCS = ApplyShadowClamping(output.positionCS);
                return output;
            }
            ENDHLSL
        }
        Pass {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
    FallBack Off
}
