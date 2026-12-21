#ifndef JIGSAW_CACHE_READ
#define JIGSAW_CACHE_READ

struct JigsawCacheRecord {
    int3 position;
    uint value;
};

#include "Assets/Resources/Compute/Bindings/Dynamic/TerrainGeneration/Structures/StructureSystem/JigsawCache.hlsl"

StructuredBuffer<uint2> jigsawCacheAddresses;
StructuredBuffer<uint4> _JigsawCacheRequests;
uint structureCacheAddress;
uint jigsawCacheEnabled;
uint jigsawSlotStride;
uint cachedSurvivorCapacity;
uint cachedFailureCapacity;
int3 cacheFirstAnchorCell;
int3 cachePlanOrigin;
uint cacheSocketPathsStart;

static const uint CACHE_SOCKET_COUNT = 6u;
static const uint CACHE_CONNECTION_START = 4u;
static const uint CACHE_PLACEMENT_START = CACHE_CONNECTION_START + CACHE_SOCKET_COUNT;
static const uint CACHE_LOCAL_PLACEMENT = 0xFFFFFFFFu;
static const uint CACHE_CONNECTION_SUCCEEDED = 1u << 6u;
static const uint CACHE_CONNECTION_FACE_SHIFT = 12u;

static const uint CACHED_ANCHOR_MIRROR = 1u;
static const uint CACHED_ANCHOR_CULLED = 2u;
static const uint CACHED_ANCHOR_PLACED = 3u;

JigsawCacheRecord MakeJigsawCacheRecord(int3 position, uint value) {
    JigsawCacheRecord record;
    record.position = position;
    record.value = value;
    return record;
}

int3 CacheCellCoord(uint index) {
    return cacheFirstAnchorCell + coordFromIndex(index);
}

uint LocalCacheCell(int3 cell) {
    int3 local = cell - cacheFirstAnchorCell;
    if (any(local < 0) || any(local >= (int)numPointsPerAxis))
        return INVALID_PATH;
    return indexFromCoord((uint3)local);
}

uint JigsawSlotAddress(uint slot) {
    return jigsawCacheAddresses[structureCacheAddress].y + slot * jigsawSlotStride;
}

bool JigsawSlotOverflows(uint slot) {
    return LoadJigsawCacheValue(slot + 1u) > CACHE_SOCKET_COUNT
        || LoadJigsawCacheValue(slot + 2u) > cachedSurvivorCapacity
        || LoadJigsawCacheValue(slot + 3u) > cachedFailureCapacity;
}

uint JigsawCacheSlot(uint index) {
    if (jigsawCacheEnabled == 0u) return INVALID_PATH;
    uint4 request = _JigsawCacheRequests[index];
    if (request.y == 0u) return INVALID_PATH;
    uint slot = JigsawSlotAddress(request.x);
    return LoadJigsawCacheRecord(slot + 1u).position.z == 0 || JigsawSlotOverflows(slot) ? INVALID_PATH : slot;
}

uint JigsawCacheOwner(uint slot, uint index) {
    return (slot + CACHE_PLACEMENT_START + cachedSurvivorCapacity + cachedFailureCapacity) * 4u + index;
}

uint CachedConnectionFace(JigsawCacheRecord connection) { return connection.value & 7u; }
uint CachedPeerFace(JigsawCacheRecord connection) { return (connection.value >> 3u) & 7u; }

anchor CachedAnchor(uint slot) {
    JigsawCacheRecord placement = LoadJigsawCacheRecord(slot);
    anchor value;
    value.pos = placement.position - cachePlanOrigin;
    value.system = asint(placement.value);
    value.state = LoadJigsawCacheRecord(slot + 1u).position.x;
    return value;
}

#endif
