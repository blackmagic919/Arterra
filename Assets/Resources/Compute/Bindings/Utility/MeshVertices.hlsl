#ifndef ARTERRA_MESHVERTICES_INCLUDED
#define ARTERRA_MESHVERTICES_INCLUDED

StructuredBuffer<uint> Vertices;
StructuredBuffer<uint> Triangles;

struct DrawVertex {
    float3 positionOS;
#ifndef COMPACT_MODEL_VERTICES
    float3 normalOS;
#endif
    int2 material;
};

DrawVertex LoadVertex(uint index) {
#ifdef COMPACT_MODEL_VERTICES
    uint word = index * 5;
#else
    uint word = index * 8;
#endif
    DrawVertex value;
    value.positionOS = asfloat(uint3(Vertices[word], Vertices[word + 1], Vertices[word + 2]));
#ifdef COMPACT_MODEL_VERTICES
    value.material = asint(uint2(Vertices[word + 3], Vertices[word + 4]));
#else
    value.normalOS = asfloat(uint3(Vertices[word + 3], Vertices[word + 4], Vertices[word + 5]));
    value.material = asint(uint2(Vertices[word + 6], Vertices[word + 7]));
#endif
    return value;
}

uint3 LoadTriangle(uint index) {
    uint word = index * 3;
    return uint3(Triangles[word], Triangles[word + 1], Triangles[word + 2]);
}

#endif
