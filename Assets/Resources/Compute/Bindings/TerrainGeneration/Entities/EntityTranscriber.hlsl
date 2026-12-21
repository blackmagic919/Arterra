#ifndef ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYTRANSCRIBER_INCLUDED
#define ARTERRA_TERRAINGENERATION_ENTITIES_ENTITYTRANSCRIBER_INCLUDED

StructuredBuffer<uint> chunkEntities;
RWStructuredBuffer<uint> _MemoryBuffer;

void CopyEntity(uint sourceIndex, uint destinationIndex) {
    const uint stride = 5;
    [unroll]
    for (uint i = 0; i < stride; i++)
        _MemoryBuffer[destinationIndex * stride + i] = chunkEntities[sourceIndex * stride + i];
}

#endif
