#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_UTILITY_COPY_NON_DYNAMIC)
#define ARTERRA_UTILITY_COPY_NON_DYNAMIC

RWStructuredBuffer<uint> CopyScratch;

uint ReadCopyWord(uint word) {
    return CopyScratch[word];
}

void WriteCopyWord(uint word, uint value) {
    CopyScratch[word] = value;
}

#endif
