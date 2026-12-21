#ifndef ARTERRA_GEOSHADER_SOURCEMESH_INCLUDED
#define ARTERRA_GEOSHADER_SOURCEMESH_INCLUDED

#include "Assets/Resources/Compute/GeoShader/VertexPacker.hlsl"

StructuredBuffer<uint> SourceVertices;
StructuredBuffer<uint> SourceTriangles;

SourceVertex LoadSourceVertex(uint index) {
    uint word = index * 8;
    SourceVertex value;
    value.positionOS = asfloat(uint3(SourceVertices[word], SourceVertices[word + 1], SourceVertices[word + 2]));
    value.normalOS = asfloat(uint3(SourceVertices[word + 3], SourceVertices[word + 4], SourceVertices[word + 5]));
    value.material = asint(uint2(SourceVertices[word + 6], SourceVertices[word + 7]));
    return value;
}

uint3 LoadSourceTriangle(uint index) {
    uint word = index * 3;
    return uint3(SourceTriangles[word], SourceTriangles[word + 1], SourceTriangles[word + 2]);
}

#endif
