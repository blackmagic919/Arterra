#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_NON_DYNAMIC

#include "Assets/Resources/Compute/Utility/ScratchWords.hlsl"

// All mesh regions share one UAV on backends that cannot alias Scratch bindings.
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
    uint word = ScratchWordIndex(element, vertexStrideWords);
    StoreScratchFloat3(MeshScratch, word, value.tri);
    StoreScratchFloat3(MeshScratch, word + 3, value.norm);
    StoreScratchInt2(MeshScratch, word + 6, value.material);
}

void StoreMeshTriangle(uint element, pInfo value) {
    const uint triangleStrideWords = 3;
    uint word = ScratchWordIndex(element, triangleStrideWords);
    StoreScratchUInt3(MeshScratch, word, uint3(value.axis[0], value.axis[1], value.axis[2]));
}

#endif
