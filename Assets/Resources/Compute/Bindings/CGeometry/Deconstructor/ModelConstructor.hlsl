#ifndef ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELCONSTRUCTOR_BINDINGS
#define ARTERRA_CGEOMETRY_DECONSTRUCTOR_MODELCONSTRUCTOR_BINDINGS

struct vertex{
    //Calculate vertex normals in vertex shader cause it's too hard to get here
    //Don't use smooth normals because out of bounds are unresolvable
    float3 tri;
    int2 material; //x = base, y = water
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
    uint word = index * 5;
    SharedScratch[word] = asuint(value.tri.x);
    SharedScratch[word + 1] = asuint(value.tri.y);
    SharedScratch[word + 2] = asuint(value.tri.z);
    SharedScratch[word + 3] = asuint(value.material.x);
    SharedScratch[word + 4] = asuint(value.material.y);
}

#endif
