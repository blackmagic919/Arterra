#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/BaseGeneration/MarchTransitionCells.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_BASEGENERATION_MARCHTRANSITIONCELLS_DYNAMIC

StructuredBuffer<uint> MapData;
RWStructuredBuffer<uint> counter;
RWStructuredBuffer<vertex> vertexes;
RWStructuredBuffer<pInfo> triangles;
RWStructuredBuffer<uint> triangleDict;

uint LoadMeshMap(uint word) {
    return MapData[word];
}

uint AppendMeshElement(uint counterWord) {
    uint element;
    InterlockedAdd(counter[counterWord], 1u, element);
    return element;
}

void StoreMeshDictionary(uint word, uint element) {
    triangleDict[word] = element;
}

void StoreMeshVertex(uint element, vertex value) {
    vertexes[element] = value;
}

void StoreMeshTriangle(uint element, pInfo value) {
    triangles[element] = value;
}

#endif
