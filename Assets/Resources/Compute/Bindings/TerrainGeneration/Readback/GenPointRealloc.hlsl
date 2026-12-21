#ifndef ARTERRA_GEN_POINT_REALLOC_BINDINGS
#define ARTERRA_GEN_POINT_REALLOC_BINDINGS

const static uint GENPT_STRIDE_4BYTE = 3 + 2;

struct GenPoint {
    int3 position;
    uint config;
    uint index;
};

#if defined(IN_PLACE)
RWStructuredBuffer<uint> SharedHeap;
#define _SourceMemory SharedHeap
#define _DestMemory SharedHeap
#else
StructuredBuffer<uint> _SourceMemory;
RWStructuredBuffer<uint> _DestMemory;
#endif

GenPoint LoadGenPoint(uint index) {
    uint word = index * GENPT_STRIDE_4BYTE;
    GenPoint value;
    value.position = int3(asint(_SourceMemory[word]), asint(_SourceMemory[word + 1]), asint(_SourceMemory[word + 2]));
    value.config = _SourceMemory[word + 3];
    value.index = _SourceMemory[word + 4];
    return value;
}

void StoreGenPoint(uint index, GenPoint value) {
    uint word = index * GENPT_STRIDE_4BYTE;
    _DestMemory[word] = asuint(value.position.x);
    _DestMemory[word + 1] = asuint(value.position.y);
    _DestMemory[word + 2] = asuint(value.position.z);
    _DestMemory[word + 3] = value.config;
    _DestMemory[word + 4] = value.index;
}

#endif
