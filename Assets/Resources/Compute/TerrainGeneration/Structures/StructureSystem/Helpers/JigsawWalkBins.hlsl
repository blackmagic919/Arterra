#ifndef JIGSAW_WALK_BINS
#define JIGSAW_WALK_BINS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/JigsawBounds.hlsl"
#include "Assets/Resources/Compute/Bindings/Dynamic/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"

uint bSTART_walkBinHeads;
uint bSTART_walkBinNodes;
uint walkStepNodeBase;
uint cachedWalkNodeBase;
int walkBinHalfExtent;
uint walkBinShift;
int walkBinsPerAxis;

// Scratch addresses use at most 31 bits. The high bit belongs to the node.
static const uint WALK_BIN_ALLOW_INTERSECTIONS = 1u << 31u;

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

bool IntersectsWalkBlocker(int3 minBounds, int3 maxBounds, uint round, bool allowIntersections, uint pathStart = INVALID_PATH) {
    bool afterWalk = pathStart != INVALID_PATH;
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
            link = node.previous & ~WALK_BIN_ALLOW_INTERSECTIONS;
            if (allowIntersections && (node.previous & WALK_BIN_ALLOW_INTERSECTIONS) != 0u)
                continue;
            // Earlier batches of this round may already have inserted their placements.
            bool isCached = cachedWalkNodeBase != 0u && index >= cachedWalkNodeBase;
            bool isStep = !isCached && index >= walkStepNodeBase;
            uint step = index - walkStepNodeBase;
            if (!afterWalk && isStep && step % walkRoundCount >= round)
                continue;

            if (!IntersectsAABB(minBounds, maxBounds, node.minBounds, node.maxBounds))
                continue;

            // EmitPaths sets the initial cull depth only for routes it emitted.
            if (afterWalk && isStep) {
                if (LoadPathCullDepth(pathStart + step / walkRoundCount) != INVALID_PATH)
                    continue;
            }

            return true;
        }
    }
    return false;
}

#endif
