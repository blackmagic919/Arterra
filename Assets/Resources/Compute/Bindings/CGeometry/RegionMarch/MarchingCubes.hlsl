#ifndef ARTERRA_CGEOMETRY_REGIONMARCH_MARCHINGCUBES_BINDINGS
#define ARTERRA_CGEOMETRY_REGIONMARCH_MARCHINGCUBES_BINDINGS

struct vertex{
    float3 tri;
    float3 norm;
    int2 info; //x = base, y = water
};

struct pInfo{
    uint axis[3];
};

RWStructuredBuffer<uint> SharedScratch;

void InterlockedAddCounterWithOriginal(uint index, uint value, out uint original) {
    uint word = index;
    InterlockedAdd(SharedScratch[word], value, original);
}

void StoreTriangleDict(uint index, uint value) {
    uint word = index;
    SharedScratch[word] = value;
}

void StoreTriangles(uint index, pInfo value) {
    uint word = index * 3;
    SharedScratch[word] = value.axis[0];
    SharedScratch[word + 1] = value.axis[1];
    SharedScratch[word + 2] = value.axis[2];
}

void StoreVertexes(uint index, vertex value) {
    uint word = index * 8;
    SharedScratch[word] = asuint(value.tri.x);
    SharedScratch[word + 1] = asuint(value.tri.y);
    SharedScratch[word + 2] = asuint(value.tri.z);
    SharedScratch[word + 3] = asuint(value.norm.x);
    SharedScratch[word + 4] = asuint(value.norm.y);
    SharedScratch[word + 5] = asuint(value.norm.z);
    SharedScratch[word + 6] = asuint(value.info.x);
    SharedScratch[word + 7] = asuint(value.info.y);
}

#endif
