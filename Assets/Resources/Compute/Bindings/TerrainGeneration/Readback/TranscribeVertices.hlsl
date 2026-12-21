#ifndef ARTERRA_TERRAINGENERATION_READBACK_TRANSCRIBEVERTICES_INCLUDED
#define ARTERRA_TERRAINGENERATION_READBACK_TRANSCRIBEVERTICES_INCLUDED

StructuredBuffer<uint> baseVertices;
RWStructuredBuffer<uint> _MemoryBuffer;

void CopyVertex(uint sourceIndex, uint destinationIndex) {
    const uint stride = 8;
    [unroll]
    for (uint i = 0; i < stride; i++)
        _MemoryBuffer[destinationIndex * stride + i] = baseVertices[sourceIndex * stride + i];
}

#endif
