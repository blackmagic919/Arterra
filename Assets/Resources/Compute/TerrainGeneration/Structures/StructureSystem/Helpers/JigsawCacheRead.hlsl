#ifndef JIGSAW_CACHE_READ
#define JIGSAW_CACHE_READ

#include "Assets/Resources/Compute/Bindings/TerrainGeneration/Structures/StructureSystem/JigsawCache.hlsl"

StructuredBuffer<uint2> _AddressDict;

uint structureCacheAddress;
uint jigsawCacheEnabled;
uint jigsawSlotStride;
int jigsawCacheAxis;
uint cacheIso;
uint cachedSurvivorCapacity;
int3 firstAnchorCell;
int3 planOrigin;
uint cacheSocketPathsStart;

static const uint CACHE_KEY_OFFSET = 3u;
static const uint CACHE_CONNECTION_START = CACHE_KEY_OFFSET + 1u;
static const uint CACHE_PLACEMENT_START = CACHE_CONNECTION_START + SOCKETS_PER_ANCHOR;
static const uint CACHE_LOCAL_PLACEMENT = 0xFFFFFFFFu;
static const uint CACHE_CONNECTION_SUCCEEDED = 1u << 6u;
// The header holds one six-bit mask for closed sockets and one for cached walks.
static const uint CACHE_CONNECTION_FACE_SHIFT = SOCKETS_PER_ANCHOR;

static const uint CACHED_ANCHOR_POSE = 1u;
static const uint CACHED_ANCHOR_RESOLVED = 2u;

JigsawCacheRecord MakeJigsawCacheRecord(int3 position, uint value) {
    JigsawCacheRecord record;
    record.position = position;
    record.value = value;
    return record;
}

int3 CacheCellCoord(uint index) {
    return firstAnchorCell + coordFromIndex(index);
}

uint LocalCacheCell(int3 cell) {
    int3 local = cell - firstAnchorCell;
    if (any(local < 0)) return INVALID_PATH;
    if (any(local >= (int)numPointsPerAxis)) return INVALID_PATH;
    return indexFromCoord((uint3)local);
}

uint JigsawSlotAddress(uint slot) {
    return _AddressDict[structureCacheAddress].y + slot * jigsawSlotStride;
}

uint JigsawSlotForCell(int3 cell) {
    int3 wrapped = cell % jigsawCacheAxis;
    wrapped += int3(wrapped < 0) * jigsawCacheAxis;
    return JigsawSlotAddress(indexFromCoordManual((uint3)wrapped, (uint)jigsawCacheAxis));
}

uint JigsawCacheSlot(int3 cell) {
    if (jigsawCacheEnabled == 0u) return INVALID_PATH;
    uint slot = JigsawSlotForCell(cell);
    if (LoadJigsawCacheRecord(slot + 1u).position.z == 0) return INVALID_PATH;
    JigsawCacheRecord key = LoadJigsawCacheRecord(slot + CACHE_KEY_OFFSET);
    if (key.value != cacheIso) return INVALID_PATH;
    if (any(key.position != cell)) return INVALID_PATH;
    if (LoadJigsawCacheValue(slot + 2u) > cachedSurvivorCapacity) return INVALID_PATH;
    return slot;
}

uint JigsawCacheOwner(uint slot, uint index) {
    return (slot + CACHE_PLACEMENT_START + cachedSurvivorCapacity) * 4u + index;
}

uint CachedPeerFace(JigsawCacheRecord connection) { return (connection.value >> 3u) & 7u; }

anchor CachedAnchor(uint slot) {
    JigsawCacheRecord placement = LoadJigsawCacheRecord(slot);
    anchor value;
    value.pos = placement.position - planOrigin;
    value.system = asint(placement.value);
    value.state = LoadJigsawCacheRecord(slot + 1u).position.x;
    return value;
}

#endif
