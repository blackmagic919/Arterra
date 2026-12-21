#ifndef ARTERRA_GEOSHADER_TRANSCRIBEGEOMETRY_BINDINGS
#define ARTERRA_GEOSHADER_TRANSCRIBEGEOMETRY_BINDINGS

struct RawTriangle {
    uint3 vertices[3];
};

struct DrawTriangle{
    RawTriangle tri;
    uint BaseSCInd;
};

struct pInfo{
    uint axis[3];
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddSubChunkInfoWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

uint LoadCounter(uint index) {
    uint word = index;
    return SharedScratch[word];
}

DrawTriangle LoadDrawTriangles(uint index) {
    uint word = index * 10;
    DrawTriangle value;
    value.tri.vertices[0].x = SharedScratch[word];
    value.tri.vertices[0].y = SharedScratch[word + 1];
    value.tri.vertices[0].z = SharedScratch[word + 2];
    value.tri.vertices[1].x = SharedScratch[word + 3];
    value.tri.vertices[1].y = SharedScratch[word + 4];
    value.tri.vertices[1].z = SharedScratch[word + 5];
    value.tri.vertices[2].x = SharedScratch[word + 6];
    value.tri.vertices[2].y = SharedScratch[word + 7];
    value.tri.vertices[2].z = SharedScratch[word + 8];
    value.BaseSCInd = SharedScratch[word + 9];
    return value;
}

uint LoadShaderPrefixes(uint index) {
    uint word = index;
    return SharedScratch[word];
}

pInfo LoadSortedTriangles(uint index) {
    uint word = index * 3;
    pInfo value;
    value.axis[0] = SharedScratch[word];
    value.axis[1] = SharedScratch[word + 1];
    value.axis[2] = SharedScratch[word + 2];
    return value;
}

uint LoadSubChunkInfo(uint index) {
    uint word = index;
    return SharedScratch[word];
}


RWStructuredBuffer<uint> _MemoryBuffer;
RWStructuredBuffer<uint> _MemoryBufferBase;

void StoreRawTriangle(uint index, RawTriangle tri) {
    [unroll]
    for (uint i = 0; i < 3; i++) {
        uint word = index * 9 + i * 3;
        _MemoryBuffer[word] = tri.vertices[i].x;
        _MemoryBuffer[word + 1] = tri.vertices[i].y;
        _MemoryBuffer[word + 2] = tri.vertices[i].z;
    }
}

void StoreBaseTriangle(uint index, pInfo tri) {
    [unroll]
    for (uint i = 0; i < 3; i++)
        _MemoryBufferBase[index * 3 + i] = tri.axis[i];
}

#endif
