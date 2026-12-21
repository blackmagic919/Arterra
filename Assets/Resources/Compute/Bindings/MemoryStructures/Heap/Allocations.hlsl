#ifndef ARTERRA_ALLOCATIONS_INCLUDED
#define ARTERRA_ALLOCATIONS_INCLUDED

RWStructuredBuffer<uint> Allocations;

uint2 LoadAllocation(uint index) {
    uint word = index * 2;
    return uint2(Allocations[word], Allocations[word + 1]);
}

void StoreAllocation(uint index, uint2 value) {
    uint word = index * 2;
    Allocations[word] = value.x;
    Allocations[word + 1] = value.y;
}

#endif
