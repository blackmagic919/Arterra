#ifndef JIGSAW_WALK_BINS
#define JIGSAW_WALK_BINS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/JigsawBounds.hlsl"
#include "Assets/Resources/Compute/Bindings/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"

uint bSTART_walkBinHeads;
uint bSTART_walkBinNodes;
uint walkStepNodeBase;
uint retryWalkStepNodeBase;
uint cachedWalkNodeBase;
int walkBinHalfExtent;
uint walkBinShift;
int walkBinsPerAxis;

// The upper two bits of the link word hold node flags. Node indices fit in 30 bits.
static const uint WALK_BIN_ALLOW_INTERSECTIONS = 1u << 31u;
static const uint WALK_BIN_COMMITTED = 1u << 30u;
static const uint WALK_BIN_LINK_MASK = WALK_BIN_COMMITTED - 1u;

int3 WalkBinCoord(int3 position) {
    return StructureBinCoord(position, walkBinShift, walkBinsPerAxis);
}

uint WalkBinHead(int3 coord) {
    return bSTART_walkBinHeads + indexFromCoordManual((uint3)coord, (uint)walkBinsPerAxis);
}

void InsertWalkBlocker(uint index, int3 minBounds, int3 maxBounds, bool allowIntersections) {
    int3 center = StructureBoundsCenter(minBounds, maxBounds);
    WalkBinNode node;
    node.minBounds = minBounds;
    node.maxBounds = maxBounds;
    // Queries run in later dispatches, after both the head and its node are written.
    ExchangeGraphWord(WalkBinHead(WalkBinCoord(center)), index + 1u, node.previous);
    if (allowIntersections)
        node.previous |= WALK_BIN_ALLOW_INTERSECTIONS;
    StoreWalkBinNode(bSTART_walkBinNodes + index, node);
}

bool IsWalkStep(uint index) {
    return index >= walkStepNodeBase && index < cachedWalkNodeBase;
}

uint WalkStepPath(uint index) {
    uint baseIndex = index < retryWalkStepNodeBase ? walkStepNodeBase : retryWalkStepNodeBase;
    return (index - baseIndex) / walkRoundCount;
}

bool IntersectsWalkBlocker(int3 minBounds, int3 maxBounds, bool allowIntersections, uint pathStart,
        uint firstOwnStep = INVALID_PATH, uint ownStepCount = 0u) {
    // Expand the search so it includes the center of every overlapping piece.
    int3 binMin = WalkBinCoord(minBounds - walkBinHalfExtent);
    int3 binMax = WalkBinCoord(maxBounds - 1 + walkBinHalfExtent);
    for (int x = binMin.x; x <= binMax.x; x++)
    for (int y = binMin.y; y <= binMax.y; y++)
    for (int z = binMin.z; z <= binMax.z; z++) {
        uint link = LoadGraphWord(WalkBinHead(int3(x, y, z)));
        [loop]
        while (link != 0u) {
            uint index = link - 1u;
            WalkBinNode node = LoadWalkBinNode(bSTART_walkBinNodes + index);
            link = node.previous & WALK_BIN_LINK_MASK;
            if (allowIntersections && (node.previous & WALK_BIN_ALLOW_INTERSECTIONS) != 0u)
                continue;
            if (IsWalkStep(index)) {
                bool committed = (node.previous & WALK_BIN_COMMITTED) != 0u;
                if (firstOwnStep == INVALID_PATH) {
                    // Caps see only complete walks that made it through emission.
                    if (!committed || LoadPathCullDepth(pathStart + WalkStepPath(index)) != INVALID_PATH)
                        continue;
                } else if (!committed && (index < firstOwnStep || index - firstOwnStep >= ownStepCount)) {
                    continue;
                }
            }

            if (IntersectsAABB(minBounds, maxBounds, node.minBounds, node.maxBounds))
                return true;
        }
    }
    return false;
}

#endif
