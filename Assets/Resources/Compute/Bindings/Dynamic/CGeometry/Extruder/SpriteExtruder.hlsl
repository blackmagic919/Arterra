#include "Assets/Resources/Compute/Bindings/NonDynamic/CGeometry/Extruder/SpriteExtruder.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_DYNAMIC)
#define ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_DYNAMIC

RWStructuredBuffer<uint> counter;
RWStructuredBuffer<uint> triangleDict;
RWStructuredBuffer<vertex> vertexes;
RWStructuredBuffer<tri> triangles;

uint AppendSpriteElements(uint word, uint count) {
    uint element;
    InterlockedAdd(counter[word], count, element);
    return element;
}

void StoreSpriteVertex(uint element, vertex value) { vertexes[element] = value; }
void StoreSpriteTriangle(uint element, tri value) { triangles[element] = value; }
void StoreSpriteIndex(uint word, uint value) { triangleDict[word] = value; }

#endif
