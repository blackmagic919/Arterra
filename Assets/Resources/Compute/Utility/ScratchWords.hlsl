#ifndef AR_TERRAIN_SCRATCH_WORDS_INCLUDED
#define AR_TERRAIN_SCRATCH_WORDS_INCLUDED

// A typed element offset becomes a word offset when the buffer has a 4-byte stride.
uint ScratchWordIndex(uint element, uint strideWords) {
    return element * strideWords;
}

void StoreScratchFloat3(RWStructuredBuffer<uint> scratch, uint word, float3 value) {
    scratch[word] = asuint(value.x);
    scratch[word + 1] = asuint(value.y);
    scratch[word + 2] = asuint(value.z);
}

void StoreScratchInt2(RWStructuredBuffer<uint> scratch, uint word, int2 value) {
    scratch[word] = asuint(value.x);
    scratch[word + 1] = asuint(value.y);
}

void StoreScratchUInt3(RWStructuredBuffer<uint> scratch, uint word, uint3 value) {
    scratch[word] = value.x;
    scratch[word + 1] = value.y;
    scratch[word + 2] = value.z;
}

#endif
