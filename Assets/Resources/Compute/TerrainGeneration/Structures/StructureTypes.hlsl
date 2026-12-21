#ifndef STRUCTURE_TYPES
#define STRUCTURE_TYPES

struct structureData {
    float3 structurePos;
    uint meta;
};

struct settings {
    uint3 size;
    int matSetStart;
    uint config;
    uint options;
};

StructuredBuffer<settings> _StructureSettings;
StructuredBuffer<uint3> _StructureIndexes; // Map, checks, modifications.

// Keep these bits in sync with StructureData.PlacementOptions.
static const uint STRUCTURE_MAP_DATA = 1u << 0;
static const uint STRUCTURE_ENTITIES = 1u << 1;
static const uint STRUCTURE_MAP_META_DATA = 1u << 2;
static const uint STRUCTURE_MODIFICATIONS = 1u << 3;
static const uint STRUCTURE_GEN_POINT = STRUCTURE_ENTITIES | STRUCTURE_MAP_META_DATA;

inline uint3 GetRot(uint meta) { return uint3((meta >> 2) & 0x3u, meta & 0x3u, (meta >> 4) & 0x3u); }
inline uint PackRot(uint3 rot) { return (rot.y & 0x3u) | ((rot.x & 0x3u) << 2) | ((rot.z & 0x3u) << 4); }
// Preserve the rotation and index fields used by jigsaw placement priority.
// Bit six survives jigsaw caching. Asset and rotation decoding ignore it.
static const uint STRUCTURE_ALLOW_INTERSECTIONS = 1u << 6u;
inline uint PackStctMeta(uint index, uint rotMeta) { return (index << 7) | (rotMeta & 0x3Fu); }
inline uint GetStructureIndex(uint meta) { return meta >> 7; }

inline bool HadRandYRot(uint config) { return (config & 0x1u) != 0; }
inline bool HadRandXRot(uint config) { return (config & 0x2u) != 0; }
inline bool HadRandZRot(uint config) { return (config & 0x4u) != 0; }

bool InBounds(uint data, uint bounds) {
    uint solid = (data >> 8) & 0xFF;
    uint liquid = (data & 0xFF) - solid;
    return liquid >= (bounds & 0xFF) && liquid <= ((bounds >> 8) & 0xFF) && solid >= ((bounds >> 16) & 0xFF) && solid <= ((bounds >> 24) & 0xFF);
}

#endif
