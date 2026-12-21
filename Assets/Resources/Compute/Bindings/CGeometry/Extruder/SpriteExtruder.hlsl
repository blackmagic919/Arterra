#ifndef ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_BINDINGS
#define ARTERRA_CGEOMETRY_EXTRUDER_SPRITEEXTRUDER_BINDINGS

struct vertex{
    float3 position;
    uint material;
    uint uv; // 2 byte -> uv
};

struct tri{ uint vertex[3]; };

RWStructuredBuffer<uint> SpriteScratch;

uint AppendSpriteElements(uint word, uint count) {
    uint element;
    InterlockedAdd(SpriteScratch[word], count, element);
    return element;
}

void StoreSpriteVertex(uint element, vertex value) {
    uint word = element * 5;
    SpriteScratch[word] = asuint(value.position.x);
    SpriteScratch[word + 1] = asuint(value.position.y);
    SpriteScratch[word + 2] = asuint(value.position.z);
    SpriteScratch[word + 3] = value.material;
    SpriteScratch[word + 4] = value.uv;
}

void StoreSpriteTriangle(uint element, tri value) {
    uint word = element * 3;
    SpriteScratch[word] = value.vertex[0];
    SpriteScratch[word + 1] = value.vertex[1];
    SpriteScratch[word + 2] = value.vertex[2];
}

void StoreSpriteIndex(uint word, uint value) {
    SpriteScratch[word] = value;
}

#endif
