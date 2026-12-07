#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_NON_DYNAMIC)
#define ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_NON_DYNAMIC

#include "Assets/Resources/Compute/Utility/ScratchWords.hlsl"

RWStructuredBuffer<uint> SpriteScratch;

uint AppendSpriteElements(uint word, uint count) {
    uint element;
    InterlockedAdd(SpriteScratch[word], count, element);
    return element;
}

void StoreSpriteVertex(uint element, vertex value) {
    uint word = ScratchWordIndex(element, 5);
    StoreScratchFloat3(SpriteScratch, word, value.position);
    SpriteScratch[word + 3] = value.material;
    SpriteScratch[word + 4] = value.uv;
}

void StoreSpriteTriangle(uint element, tri value) {
    uint word = ScratchWordIndex(element, 3);
    StoreScratchUInt3(SpriteScratch, word, uint3(value.vertex[0], value.vertex[1], value.vertex[2]));
}

void StoreSpriteIndex(uint word, uint value) {
    SpriteScratch[word] = value;
}

#endif
