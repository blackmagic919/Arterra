#include "Assets/Resources/Compute/Utility/LambertShade.hlsl"

struct matTerrain{
    int textureIndex;
    float baseTextureScale;
    uint modelIndex;
    int geoShaderInd;
};

StructuredBuffer<matTerrain> _MatTerrainData;
Texture2DArray _Textures;
SamplerState sampler_Textures;

struct v2f
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
#ifdef INDIRECT
    nointerpolation uint2 materials : TEXCOORD2;
    float2 cornerWeightDifferences : TEXCOORD3;
#else
    nointerpolation int material : TEXCOORD2;
#endif
};

#ifdef INDIRECT

float4x4 _LocalToWorld;

struct DrawVertex{
    float3 positionOS;
    float3 normalOS;
    int2 material;
};

struct vInfo{
    uint axis[3];
};

StructuredBuffer<DrawVertex> Vertices;
StructuredBuffer<vInfo> Triangles;
StructuredBuffer<uint2> _AddressDict;
uint triAddress;
uint vertAddress;

float3 safeNormalize(float3 n) {
    return (dot(n, n) > 1e-12) ? normalize(n) : float3(0,1,0);
}

v2f vert (uint vertexID: SV_VertexID){
    v2f o = (v2f)0;

    uint corner = vertexID % 3u;
    uint triangleIndex = _AddressDict[triAddress].y + vertexID / 3u;
    uint vertexStart = _AddressDict[vertAddress].y;
    uint3 cornerIndices = vertexStart + uint3(Triangles[triangleIndex].axis[0],
        Triangles[triangleIndex].axis[1], Triangles[triangleIndex].axis[2]);
    DrawVertex input = Vertices[cornerIndices[corner]];

    o.positionWS = mul(_LocalToWorld, float4(input.positionOS, 1)).xyz;
    o.normalWS = safeNormalize(mul(_LocalToWorld, float4(input.normalOS, 0)).xyz);
    o.positionCS = TransformWorldToHClip(o.positionWS);
    // Pack the first two 15-bit IDs into separate halves of the first word.
    uint firstMaterial = (uint)Vertices[cornerIndices.x].material.x;
    uint secondMaterial = (uint)Vertices[cornerIndices.y].material.x;
    o.materials = uint2(firstMaterial | (secondMaterial << 16),
        (uint)Vertices[cornerIndices.z].material.x);
    float thirdWeight = corner == 2u ? 1.0 : 0.0;
    o.cornerWeightDifferences = float2(corner == 0u ? 1.0 : 0.0,
        corner == 1u ? 1.0 : 0.0) - thirdWeight;
    return o;
}

#else

struct appdata
{
    float3 vertex : POSITION;
    float3 normal : NORMAL;
    int2 material: TEXCOORD0;
};

v2f vert (appdata v)
{
    v2f o = (v2f)0;

    VertexPositionInputs posInputs = GetVertexPositionInputs(v.vertex.xyz);
	VertexNormalInputs normInputs = GetVertexNormalInputs(v.normal.xyz);

    o.positionCS = posInputs.positionCS;
    o.positionWS = posInputs.positionWS;
    o.normalWS = normInputs.normalWS;
    o.material = v.material.x;
    return o;
}

#endif


float3 triplanar(float3 worldPos, float scale, float3 blendAxes, int texInd){
    float3 scaledWorldPos = worldPos / scale;
    
    float3 xProjection = _Textures.Sample(sampler_Textures, float3(scaledWorldPos.y, scaledWorldPos.z, texInd)).xyz * blendAxes.x;
    float3 yProjection = _Textures.Sample(sampler_Textures, float3(scaledWorldPos.x, scaledWorldPos.z, texInd)).xyz * blendAxes.y;
    float3 zProjection = _Textures.Sample(sampler_Textures, float3(scaledWorldPos.x, scaledWorldPos.y, texInd)).xyz * blendAxes.z;

    return xProjection + yProjection + zProjection;
}


float3 frag (v2f IN) : SV_Target
{
    float3 blendAxes = abs(IN.normalWS);
    blendAxes /= blendAxes.x + blendAxes.y + blendAxes.z;

#ifdef INDIRECT
    float2 differences = IN.cornerWeightDifferences;
    uint material = differences.y > differences.x ? (IN.materials.x >> 16) : (IN.materials.x & 0xFFFFu);
    if (max(differences.x, differences.y) < 0.0)
        material = IN.materials.y;
#else
    int material = IN.material;
#endif
    matTerrain tInfo =  _MatTerrainData[material];

    float3 normalWS = normalize(IN.normalWS);
	float3 albedo = triplanar(IN.positionWS, tInfo.baseTextureScale, blendAxes, tInfo.textureIndex);

	return LambertShade(albedo, normalWS, IN.positionWS);
}