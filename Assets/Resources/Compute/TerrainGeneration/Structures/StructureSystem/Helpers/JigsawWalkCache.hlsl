#ifndef JIGSAW_WALK_CACHE
#define JIGSAW_WALK_CACHE

#include "Assets/Resources/Compute/Bindings/TerrainGeneration/Structures/StructureSystem/JigsawCache.hlsl"

StructuredBuffer<uint2> _AddressDict;
uint walkCacheAddress;
uint walkCacheSlots;
uint walkCacheStride;
uint walkCacheIso;
uint walkCacheEnabled;
uint walkCacheBlockerLimit;
uint walkCacheCoordinateLimit;
uint bCOUNT_walkMisses;
uint bSTART_walkMisses;
uint bSTART_walkCacheOwners;
int3 walkCacheFirstCell;
int3 walkCachePlanOrigin;
int walkCacheGridOffset;
uint walkCacheCellShift;
int walkCacheStructureSpan;
int walkCacheTransitionOffset;

// Bounds and outcome, endpoint poses, socket/config key, then the source frame.
// The move tokens and exact anchor records follow this header.
static const uint WALK_CACHE_HEADERS = 6u;
static const uint WALK_CACHE_DOCKED = 1u << 31u;
static const uint WALK_CACHE_SAME_WINDOW = 1u << 31u;
static const uint WALK_CACHE_SHARED_COORDINATES = 1u << 31u;

JigsawCacheRecord WalkCacheRecord(int3 position, uint value) {
    JigsawCacheRecord record;
    record.position = position;
    record.value = value;
    return record;
}

uint WalkCacheSlot(int3 a, int3 b, uint2 faces) {
    uint key = Random(a) ^ Random(Random(b) + 1u) ^ Random(faces.x * SOCKETS_PER_ANCHOR + faces.y);
    return key & (walkCacheSlots - 1u);
}

uint WalkCacheAddress(uint slot) {
    return _AddressDict[walkCacheAddress].y + slot * walkCacheStride;
}

uint WalkCacheBlockers(uint address) {
    return address + WALK_CACHE_HEADERS + (walkRoundCount + 3u) / 4u;
}

bool EqualWalkCacheRecord(JigsawCacheRecord a, JigsawCacheRecord b) {
    return all(a.position == b.position) && a.value == b.value;
}

bool WalkCacheKeyMatches(uint address, anchor a, anchor b, int3 aWorld, int3 bWorld, uint2 faces) {
    return EqualWalkCacheRecord(LoadJigsawCacheRecord(address + 2u), WalkCacheRecord(aWorld, asuint(a.state))) &&
        EqualWalkCacheRecord(LoadJigsawCacheRecord(address + 3u), WalkCacheRecord(bWorld, asuint(b.state))) &&
        EqualWalkCacheRecord(LoadJigsawCacheRecord(address + 4u),
            WalkCacheRecord(int3(faces, a.system), walkCacheIso));
}

// Match the exact anchor list in cell order. Its bounds cover every candidate
// around the tips visited by this search, including the final failed step.
bool WalkCacheContext(uint address, int3 low, int3 high, bool write, uint expected, out uint count) {
    int3 first = ((low - (walkCacheStructureSpan - 1) - walkCacheGridOffset) >> walkCacheCellShift) - walkCacheFirstCell;
    int3 last = ((high - 1 - walkCacheGridOffset) >> walkCacheCellShift) - walkCacheFirstCell;
    first = max(first, 0);
    last = min(last, (int)numPointsPerAxis - 1);
    int3 span = max(last - first + 1, 0);
    count = 0u;
    if (span.x * span.y * span.z > 512)
        return false;

    uint records = WalkCacheBlockers(address);
    for (int x = first.x; x <= last.x; x++)
    for (int y = first.y; y <= last.y; y++)
    for (int z = first.z; z <= last.z; z++) {
        uint cell = indexFromCoord(uint3(x, y, z));
        anchor entry = LoadAnchors(bSTART_anchors + cell);
        if (entry.state == -1)
            continue;

        int3 world = entry.pos + walkCachePlanOrigin;
        uint2 piece = UnpackStct(asuint(entry.state));
        int3 maxBounds = StructureBoundsMax(world, _SystemStructures[piece.y].structureIndex, piece.x);
        if (!IntersectsAABB(low, high, world, maxBounds))
            continue;

        if (count >= (write ? walkCacheBlockerLimit : expected))
            return false;
        JigsawCacheRecord record = WalkCacheRecord(world, asuint(entry.state));
        if (write)
            StoreJigsawCacheRecord(records + count, record);
        else if (!EqualWalkCacheRecord(record, LoadJigsawCacheRecord(records + count)))
            return false;
        count++;
    }
    return write || count == expected;
}

bool ReplayWalkCandidate(uint path, uint address, uint2 sockets) {
    JigsawCacheRecord low = LoadJigsawCacheRecord(address);
    if (low.value == 0u)
        return false;
    JigsawCacheRecord high = LoadJigsawCacheRecord(address + 1u);
    JigsawCacheRecord window = LoadJigsawCacheRecord(address + 5u);
    bool sameOrigin = all(window.position == walkCachePlanOrigin);
    bool sameWindow = sameOrigin && (window.value & ~WALK_CACHE_SHARED_COORDINATES) == numPointsPerAxis;

    // The same window elects the same anchors. Other windows have to match
    // the anchor snapshot and represent every terrain sample exactly.
    if (!sameWindow) {
        if (low.value > walkCacheBlockerLimit + 1u)
            return false;
        if (!sameOrigin && ((window.value & WALK_CACHE_SHARED_COORDINATES) == 0u ||
                walkCacheCoordinateLimit == 0u ||
                any(abs((float3)low.position) > (float)walkCacheCoordinateLimit) ||
                any(abs((float3)high.position) > (float)walkCacheCoordinateLimit)))
            return false;

        uint count;
        if (!WalkCacheContext(address, low.position, high.position, false, low.value - 1u, count))
            return false;
    }

    WalkState state;
    state.steps = high.value & ~WALK_CACHE_DOCKED;
    state.connected = (high.value & WALK_CACHE_DOCKED) != 0u ? 1u : 0u;
    WalkRoute route;
    if (state.steps > walkRoundCount || !LoadRoute(sockets, bSTART_anchors, route))
        return false;

    uint stateIndex = bSTART_stepStates + path;
    StoreWalkState(stateIndex, state);
    StoreGraphWord(walkSelection.x + path, WALK_PENDING);
    uint tokens = (address + WALK_CACHE_HEADERS) * 4u;
    for (uint step = 0u; step < state.steps; step++) {
        uint token = jigsawCacheWords[tokens + step];
        StoreWalkMove(stateIndex, step, token);
        if (state.connected == 0u)
            continue;

        TransDeltas move = LoadTransition(token);
        bool end = (token & END_TIP) != 0u;
        int3 tip = end ? route.end.position : route.start.position;
        int3 origin = tip + move.originDelta;
        uint2 meta = UnpackStct(asuint(move.structMeta));
        int3 maxBounds = StructureBoundsMax(origin, _SystemStructures[meta.y].structureIndex, meta.x);
        InsertWalkBlocker(walkStepNodeBase + path * walkRoundCount + step, origin, maxBounds,
            (move.socketFlags & SOCKET_ALLOW_INTERSECTIONS) != 0u);
        if (end)
            route.end.position += move.deltaPosition;
        else
            route.start.position += move.deltaPosition;
    }
    return true;
}

[numthreads(PATHS_PER_GROUP, 1, 1)]
void LoadWalkCandidates(uint3 id : SV_DispatchThreadID) {
    if (id.x >= (uint)LoadCounters(bCOUNT_paths))
        return;

    uint2 sockets = LoadPathSockets(bSTART_paths + id.x);
    uint2 cells = sockets / SOCKETS_PER_ANCHOR;
    uint2 faces = sockets % SOCKETS_PER_ANCHOR;
    anchor a = LoadAnchors(bSTART_anchors + cells.x);
    anchor b = LoadAnchors(bSTART_anchors + cells.y);
    int3 aWorld = a.pos + walkCachePlanOrigin;
    int3 bWorld = b.pos + walkCachePlanOrigin;
    uint slot = WalkCacheSlot(aWorld, bWorld, faces);
    uint address = WalkCacheAddress(slot);
    if (LoadJigsawCacheValue(address) != 0u && WalkCacheKeyMatches(address, a, b, aWorld, bWorld, faces)) {
        if (ReplayWalkCandidate(id.x, address, sockets))
            return;
    }

    int index;
    InterlockedAddCountersWithOriginal(bCOUNT_walkMisses, 1, index);
    StoreWalkQueue(bSTART_walkMisses + (uint)index, id.x);
    // Exactly one miss may publish to a hash slot. Collisions only evict work.
    MaxGraphWord(bSTART_walkCacheOwners + slot, id.x + 1u);
}

[numthreads(PATHS_PER_GROUP, 1, 1)]
void SaveWalkCandidates(uint3 id : SV_DispatchThreadID) {
    if (id.x >= (uint)LoadCounters(bCOUNT_walkMisses))
        return;

    uint path = LoadWalkQueue(bSTART_walkMisses + id.x);
    uint2 sockets = LoadPathSockets(bSTART_paths + path);
    uint2 cells = sockets / SOCKETS_PER_ANCHOR;
    uint2 faces = sockets % SOCKETS_PER_ANCHOR;
    anchor a = LoadAnchors(bSTART_anchors + cells.x);
    anchor b = LoadAnchors(bSTART_anchors + cells.y);
    int3 aWorld = a.pos + walkCachePlanOrigin;
    int3 bWorld = b.pos + walkCachePlanOrigin;
    uint slot = WalkCacheSlot(aWorld, bWorld, faces);
    if (LoadGraphWord(bSTART_walkCacheOwners + slot) != path + 1u)
        return;

    WalkRoute route;
    if (!LoadRoute(sockets, bSTART_anchors, route))
        return;

    uint address = WalkCacheAddress(slot);
    StoreJigsawCacheValue(address, 0u);
    uint stateIndex = bSTART_stepStates + path;
    WalkState state = LoadWalkState(stateIndex);
    uint tokens = (address + WALK_CACHE_HEADERS) * 4u;
    int3 low = min(route.start.position, route.end.position);
    int3 high = max(route.start.position, route.end.position);
    for (uint step = 0u; step < state.steps; step++) {
        uint token = LoadWalkMove(stateIndex, step);
        jigsawCacheWords[tokens + step] = token;
        TransDeltas move = LoadTransition(token);
        if ((token & END_TIP) != 0u)
            route.end.position += move.deltaPosition;
        else
            route.start.position += move.deltaPosition;
        low = min(low, min(route.start.position, route.end.position));
        high = max(high, max(route.start.position, route.end.position));
    }

    // At each visited tip a candidate can start at most one atlas offset away
    // and extend by at most one prefab span.
    low += walkCachePlanOrigin - walkCacheTransitionOffset;
    high += walkCachePlanOrigin + walkCacheTransitionOffset + walkCacheStructureSpan;
    uint count;
    bool hasSnapshot = WalkCacheContext(address, low, high, true, 0u, count);

    StoreJigsawCacheRecord(address + 1u, WalkCacheRecord(high, state.steps | (state.connected != 0u ? WALK_CACHE_DOCKED : 0u)));
    StoreJigsawCacheRecord(address + 2u, WalkCacheRecord(aWorld, asuint(a.state)));
    StoreJigsawCacheRecord(address + 3u, WalkCacheRecord(bWorld, asuint(b.state)));
    StoreJigsawCacheRecord(address + 4u, WalkCacheRecord(int3(faces, a.system), walkCacheIso));
    uint window = numPointsPerAxis | (walkCacheCoordinateLimit != 0u ? WALK_CACHE_SHARED_COORDINATES : 0u);
    StoreJigsawCacheRecord(address + 5u, WalkCacheRecord(walkCachePlanOrigin, window));
    StoreJigsawCacheRecord(address, WalkCacheRecord(low, hasSnapshot ? count + 1u : WALK_CACHE_SAME_WINDOW));
}

[numthreads(128, 1, 1)]
void ClearWalkCache(uint3 id : SV_DispatchThreadID) {
    if (id.x < walkCacheSlots)
        StoreJigsawCacheValue(WalkCacheAddress(id.x), 0u);
}

#endif
