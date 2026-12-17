#ifndef JIGSAW_WALK_BINS
#define JIGSAW_WALK_BINS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/JigsawBounds.hlsl"
#include "Assets/Resources/Compute/Bindings/Dynamic/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"

uint bSTART_walkBinHeads;
uint bSTART_walkBinNodes;
uint walkStepNodeBase;
int walkBinHalfExtent;
uint walkBinShift;
int walkBinsPerAxis;

int3 WalkBinCoord(int3 position) {
    return clamp((position - oCellOffset) >> walkBinShift, 0, walkBinsPerAxis - 1);
}

uint WalkBinHead(int3 coord) {
    return bSTART_walkBinHeads + indexFromCoordManual((uint3)coord, (uint)walkBinsPerAxis);
}

void InsertWalkBlocker(uint index, int3 minBounds, int3 maxBounds) {
    int3 center = minBounds + (maxBounds - minBounds) / 2;
    WalkBinNode node;
    node.minBounds = minBounds;
    node.maxBounds = maxBounds;
    // Queries run in later dispatches, after both the head and its node are written.
    ExchangeGraphWord(WalkBinHead(WalkBinCoord(center)), index + 1u, node.previous);
    StoreWalkBinNode(bSTART_walkBinNodes + index, node);
}

bool IntersectsWalkBlocker(int3 minBounds, int3 maxBounds, uint round) {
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
            link = node.previous;
            // Earlier batches of this round may already have inserted their placements.
            if (index >= walkStepNodeBase && (index - walkStepNodeBase) % walkRoundCount >= round)
                continue;

            if (IntersectsAABB(minBounds, maxBounds, node.minBounds, node.maxBounds))
                return true;
        }
    }
    return false;
}

#endif
