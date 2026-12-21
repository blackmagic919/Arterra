#ifndef ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_BINDINGS
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_BINDINGS

struct vertex{
    float3 tri;
    float3 norm;
    int2 material;
};

struct pInfo{
    uint axis[3];
};

struct FaceInfo{
    float transWidth;
    float transStart;
    uint dictStart;
    uint data;
};

RWStructuredBuffer<uint> MeshScratch;

uint LoadMeshMap(uint word) {
    return MeshScratch[word];
}

uint AppendMeshElement(uint counterWord) {
    uint element;
    InterlockedAdd(MeshScratch[counterWord], 1u, element);
    return element;
}

void StoreMeshDictionary(uint word, uint element) {
    MeshScratch[word] = element;
}

void StoreMeshVertex(uint element, vertex value) {
    const uint vertexStrideWords = 3 + 3 + 2;
    uint word = element * vertexStrideWords;
    MeshScratch[word] = asuint(value.tri.x);
    MeshScratch[word + 1] = asuint(value.tri.y);
    MeshScratch[word + 2] = asuint(value.tri.z);
    MeshScratch[word + 3] = asuint(value.norm.x);
    MeshScratch[word + 4] = asuint(value.norm.y);
    MeshScratch[word + 5] = asuint(value.norm.z);
    MeshScratch[word + 6] = asuint(value.material.x);
    MeshScratch[word + 7] = asuint(value.material.y);
}

void StoreMeshTriangle(uint element, pInfo value) {
    const uint triangleStrideWords = 3;
    uint word = element * triangleStrideWords;
    MeshScratch[word] = value.axis[0];
    MeshScratch[word + 1] = value.axis[1];
    MeshScratch[word + 2] = value.axis[2];
}

StructuredBuffer<uint> FaceProperty;

FaceInfo LoadFace(uint index) {
    uint word = index * 4;
    FaceInfo face;
    face.transWidth = asfloat(FaceProperty[word]);
    face.transStart = asfloat(FaceProperty[word + 1]);
    face.dictStart = FaceProperty[word + 2];
    face.data = FaceProperty[word + 3];
    return face;
}

#endif
