#if !defined(DTYPE_BINDINGS) && !defined(ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_NON_DYNAMIC)
#define ARTERRA_TERRAINGENERATION_STRUCTURES_STRUCTURESYSTEM_JIGSAWWORKSPACE_NON_DYNAMIC

RWStructuredBuffer<uint> SharedScratch;

WalkBinNode LoadWalkBinNode(uint index) {
    uint word = index * 7u;
    WalkBinNode node;
    node.minBounds = int3(asint(SharedScratch[word]), asint(SharedScratch[word + 1u]), asint(SharedScratch[word + 2u]));
    node.maxBounds = int3(asint(SharedScratch[word + 3u]), asint(SharedScratch[word + 4u]), asint(SharedScratch[word + 5u]));
    node.previous = SharedScratch[word + 6u];
    return node;
}

void StoreWalkBinNode(uint index, WalkBinNode node) {
    uint word = index * 7u;
    SharedScratch[word] = asuint(node.minBounds.x);
    SharedScratch[word + 1u] = asuint(node.minBounds.y);
    SharedScratch[word + 2u] = asuint(node.minBounds.z);
    SharedScratch[word + 3u] = asuint(node.maxBounds.x);
    SharedScratch[word + 4u] = asuint(node.maxBounds.y);
    SharedScratch[word + 5u] = asuint(node.maxBounds.z);
    SharedScratch[word + 6u] = node.previous;
}

uint LoadGraphWord(uint index) { return SharedScratch[index]; }
void StoreGraphWord(uint index, uint value) { SharedScratch[index] = value; }

void ExchangeGraphWord(uint index, uint value, out uint previous) {
    InterlockedExchange(SharedScratch[index], value, previous);
}

void OrGraphWord(uint index, uint value, out uint previous) {
    InterlockedOr(SharedScratch[index], value, previous);
}

uint2 LoadGraphPair(uint index) {
    uint word = index * 2u;
    return uint2(SharedScratch[word], SharedScratch[word + 1u]);
}

void StoreGraphPair(uint index, uint2 value) {
    uint word = index * 2u;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1u] = value.y;
}

uint3 LoadGraphEdge(uint index) {
    uint word = index * 3u;
    return uint3(SharedScratch[word], SharedScratch[word + 1u], SharedScratch[word + 2u]);
}

void StoreGraphEdge(uint index, uint3 value) {
    uint word = index * 3u;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1u] = value.y;
    SharedScratch[word + 2u] = value.z;
}

uint4 LoadGraphTip(uint index) {
    uint word = index * 4u;
    return uint4(SharedScratch[word], SharedScratch[word + 1u],
                 SharedScratch[word + 2u], SharedScratch[word + 3u]);
}

void StoreGraphTip(uint index, uint4 value) {
    uint word = index * 4u;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1u] = value.y;
    SharedScratch[word + 2u] = value.z;
    SharedScratch[word + 3u] = value.w;
}

uint LoadAnchorWord(uint index) { return SharedScratch[index]; }
void StoreAnchorWord(uint index, uint value) { SharedScratch[index] = value; }

void InterlockedMaxAnchorWord(uint index, uint value) {
    InterlockedMax(SharedScratch[index], value);
}

void InterlockedAddCountersWithOriginal(uint index, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedAdd(SharedScratch[word], asuint(value), previous);
    original = asint(previous);
}

void InterlockedOrAnchorConnections(uint index, uint value) {
    uint word = index;
    InterlockedOr(SharedScratch[word], value);
}

uint LoadAnchorConnections(uint index) {
    uint word = index;
    return SharedScratch[word];
}

int LoadAnchorDict(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

uint3 LoadAnchorPaths(uint index) {
    uint word = index * 3;
    uint3 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    value.z = SharedScratch[word + 2];
    return value;
}

anchor LoadAnchors(uint index) {
    uint word = index * 5;
    anchor value;
    value.pos.x = asint(SharedScratch[word]);
    value.pos.y = asint(SharedScratch[word + 1]);
    value.pos.z = asint(SharedScratch[word + 2]);
    value.system = asint(SharedScratch[word + 3]);
    value.state = asint(SharedScratch[word + 4]);
    return value;
}

int LoadCounters(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

void StoreAnchorDict(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreAnchors(uint index, anchor value) {
    uint word = index * 5;
    SharedScratch[word] = asuint(value.pos.x);
    SharedScratch[word + 1] = asuint(value.pos.y);
    SharedScratch[word + 2] = asuint(value.pos.z);
    SharedScratch[word + 3] = asuint(value.system);
    SharedScratch[word + 4] = asuint(value.state);
}

void StoreAnchorPaths(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

void StoreIntermediateStructure(uint index, intermediateStructureData value) {
    uint word = index * 6;
    SharedScratch[word] = asuint(value.structure.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structure.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structure.structurePos.z);
    SharedScratch[word + 3] = value.structure.meta;
    SharedScratch[word + 4] = value.info.x;
    SharedScratch[word + 5] = value.info.y;
}

void StoreSocketCaps(uint index, uint3 value) {
    uint word = index * 3;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
    SharedScratch[word + 2] = value.z;
}

void CompareExchangeCounters(uint index, int expected, int value, out int previous) {
    uint result;
    InterlockedCompareExchange(SharedScratch[index], asuint(expected), asuint(value), result);
    previous = asint(result);
}

uint3 LoadSocketCaps(uint index) {
    uint word = index * 3;
    return uint3(SharedScratch[word], SharedScratch[word + 1], SharedScratch[word + 2]);
}

void StoreDanglingDepths(uint index, uint2 value) {
    uint word = index * 2;
    SharedScratch[word] = value.x;
    SharedScratch[word + 1] = value.y;
}

void InterlockedCompareExchangeBinHeadsWithOriginal(uint index, int compareValue, int value, out int original) {
    uint word = index;
    uint previous;
    InterlockedCompareExchange(SharedScratch[word], asuint(compareValue), asuint(value), previous);
    original = asint(previous);
}

void InterlockedMinDanglingDepthsX(uint index, uint value) {
    uint word = index * 2;
    InterlockedMin(SharedScratch[word], value);
}

void InterlockedMinMaxDepths(uint index, int value) {
    uint word = index;
    uint observed = SharedScratch[word];
    [allow_uav_condition]
    while (value < asint(observed)) {
        uint previous;
        InterlockedCompareExchange(SharedScratch[word], observed, asuint(value), previous);
        if (previous == observed) break;
        observed = previous;
    }
}

int LoadBinHeads(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

BinNode LoadBinList(uint index) {
    uint word = index * 2;
    BinNode value;
    value.prev = asint(SharedScratch[word]);
    value.structIndex = asint(SharedScratch[word + 1]);
    return value;
}

uint2 LoadDanglingDepths(uint index) {
    uint word = index * 2;
    uint2 value;
    value.x = SharedScratch[word];
    value.y = SharedScratch[word + 1];
    return value;
}

intermediateStructureData LoadIntermediateStructures(uint index) {
    uint word = index * 6;
    intermediateStructureData value;
    value.structure.structurePos.x = asfloat(SharedScratch[word]);
    value.structure.structurePos.y = asfloat(SharedScratch[word + 1]);
    value.structure.structurePos.z = asfloat(SharedScratch[word + 2]);
    value.structure.meta = SharedScratch[word + 3];
    value.info.x = SharedScratch[word + 4];
    value.info.y = SharedScratch[word + 5];
    return value;
}

int LoadMaxDepths(uint index) {
    uint word = index;
    return asint(SharedScratch[word]);
}

void StoreBinHeads(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreBinListPrev(uint index, int value) {
    uint word = index * 2;
    SharedScratch[word] = asuint(value);
}

void StoreBinListStructIndex(uint index, int value) {
    uint word = index * 2;
    SharedScratch[word + 1] = asuint(value);
}

void StoreCounters(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

void StoreFinalStructures(uint index, structureData value) {
    uint word = index * 4;
    SharedScratch[word] = asuint(value.structurePos.x);
    SharedScratch[word + 1] = asuint(value.structurePos.y);
    SharedScratch[word + 2] = asuint(value.structurePos.z);
    SharedScratch[word + 3] = value.meta;
}

void StoreMaxDepths(uint index, int value) {
    uint word = index;
    SharedScratch[word] = asuint(value);
}

uint LoadWalkQueue(uint index) {
    return SharedScratch[index];
}

void StoreWalkQueue(uint index, uint path) {
    SharedScratch[index] = path;
}

WalkTip LoadRouteTip(uint word) {
    WalkTip tip;
    tip.position = int3(asint(SharedScratch[word]), asint(SharedScratch[word + 1u]), asint(SharedScratch[word + 2u]));
    tip.port = SharedScratch[word + 3u];
    tip.face = SharedScratch[word + 4u];
    return tip;
}

void StoreRouteTipAtWord(uint word, WalkTip tip) {
    SharedScratch[word] = asuint(tip.position.x);
    SharedScratch[word + 1u] = asuint(tip.position.y);
    SharedScratch[word + 2u] = asuint(tip.position.z);
    SharedScratch[word + 3u] = tip.port;
    SharedScratch[word + 4u] = tip.face;
}

WalkRoute LoadWalkRoute(uint index) {
    uint word = index * 13u;
    WalkRoute route;
    route.start = LoadRouteTip(word);
    route.end = LoadRouteTip(word + 5u);
    route.reachabilityWords = uint2(SharedScratch[word + 10u], SharedScratch[word + 11u]);
    route.seed = SharedScratch[word + 12u];
    return route;
}

void StoreWalkRoute(uint index, WalkRoute route) {
    uint word = index * 13u;
    StoreRouteTipAtWord(word, route.start);
    StoreRouteTipAtWord(word + 5u, route.end);
    SharedScratch[word + 10u] = route.reachabilityWords.x;
    SharedScratch[word + 11u] = route.reachabilityWords.y;
    SharedScratch[word + 12u] = route.seed;
}

int3 LoadRouteTipPosition(uint index, bool endTip) {
    return LoadRouteTip(index * 13u + (endTip ? 5u : 0u)).position;
}

void StoreRouteTip(uint index, bool endTip, WalkTip tip) {
    StoreRouteTipAtWord(index * 13u + (endTip ? 5u : 0u), tip);
}

uint LoadWalkWinner(uint index) {
    return SharedScratch[index * 6u + 5u];
}

WalkTerrainState LoadWalkTerrain(uint index) {
    uint word = index * 6u;
    WalkTerrainState state;
    state.firstTipCandidate = SharedScratch[word];
    state.secondTipCandidate = SharedScratch[word + 1u];
    state.firstTipCount = SharedScratch[word + 2u];
    state.secondTipCount = SharedScratch[word + 3u];
    state.first = SharedScratch[word + 4u];
    state.winner = SharedScratch[word + 5u];
    return state;
}

void StoreTipCandidates(uint index, uint tipOrder, uint candidate, uint count) {
    uint word = index * 6u + tipOrder;
    SharedScratch[word] = candidate;
    SharedScratch[word + 2u] = count;
}

void StoreFirstTerrainResult(uint index, uint first, uint winner) {
    uint word = index * 6u;
    SharedScratch[word + 4u] = first;
    SharedScratch[word + 5u] = winner;
}

void CompareExchangeWalkWinner(uint index, uint expected, uint candidate, out uint previous) {
    InterlockedCompareExchange(SharedScratch[index * 6u + 5u], expected, candidate, previous);
}

WalkState LoadWalkState(uint index) {
    uint word = index * (2u + WALK_ROUNDS);
    WalkState state;
    state.steps = SharedScratch[word];
    state.connected = SharedScratch[word + 1u];
    return state;
}

void StoreWalkState(uint index, WalkState state) {
    uint word = index * (2u + WALK_ROUNDS);
    SharedScratch[word] = state.steps;
    SharedScratch[word + 1u] = state.connected;
}

uint LoadWalkMove(uint index, uint step) {
    return SharedScratch[index * (2u + WALK_ROUNDS) + 2u + step];
}

void StoreWalkMove(uint index, uint step, uint token) {
    SharedScratch[index * (2u + WALK_ROUNDS) + 2u + step] = token;
}

WalkCandidate LoadWalkCandidate(uint index) {
    uint word = index * 3u;
    WalkCandidate candidate;
    candidate.rank = SharedScratch[word];
    candidate.token = SharedScratch[word + 1u];
    candidate.order = SharedScratch[word + 2u];
    return candidate;
}

void StoreWalkCandidate(uint index, WalkCandidate candidate) {
    uint word = index * 3u;
    SharedScratch[word] = candidate.rank;
    SharedScratch[word + 1u] = candidate.token;
    SharedScratch[word + 2u] = candidate.order;
}

#endif
