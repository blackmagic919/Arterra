#ifndef ARTERRA_UTILITY_COPY_BINDINGS
#define ARTERRA_UTILITY_COPY_BINDINGS

#if defined(IN_PLACE)
RWStructuredBuffer<uint> CopyScratch;

uint ReadCopyWord(uint word) {
    return CopyScratch[word];
}

void WriteCopyWord(uint word, uint value) {
    CopyScratch[word] = value;
}

#else
StructuredBuffer<uint> source;
RWStructuredBuffer<uint> destination;

uint ReadCopyWord(uint word) {
    return source[word];
}

void WriteCopyWord(uint word, uint value) {
    destination[word] = value;
}
#endif
#endif
