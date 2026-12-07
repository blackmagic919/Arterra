#include "Assets/Resources/Compute/Bindings/NonDynamic/Utility/Copy.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_UTILITY_COPY_DYNAMIC)
#define ARTERRA_UTILITY_COPY_DYNAMIC

StructuredBuffer<uint> source;
RWStructuredBuffer<uint> destination;

uint ReadCopyWord(uint word) {
    return source[word];
}

void WriteCopyWord(uint word, uint value) {
    destination[word] = value;
}

#endif
