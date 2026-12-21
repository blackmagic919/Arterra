#ifndef ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDSHADER_INCLUDED
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_GRIDSHADER_INCLUDED

struct DrawVertex {
    int3 positionOS;
};

StructuredBuffer<uint> VertexBuffer;

DrawVertex LoadGridVertex(uint index) {
    uint word = index * 3;
    DrawVertex value;
    value.positionOS = asint(uint3(VertexBuffer[word], VertexBuffer[word + 1], VertexBuffer[word + 2]));
    return value;
}

#endif
