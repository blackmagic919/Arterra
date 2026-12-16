#ifndef JIGSAW_REACHABILITY
#define JIGSAW_REACHABILITY



StructuredBuffer<uint> _JigsawReachability;
static const uint MAX_BAKED_RANK = 15u;
uint reachabilityRadius;

static const uint YAW_FACES[4][6] = {
    { 0u, 1u, 2u, 3u, 4u, 5u },
    { 5u, 1u, 0u, 2u, 4u, 3u },
    { 3u, 1u, 5u, 0u, 4u, 2u },
    { 2u, 1u, 3u, 5u, 4u, 0u }
};

uint YawPair(uint2 faces, uint yaw) {
    return YAW_FACES[yaw][faces.x] * 6u + YAW_FACES[yaw][faces.y];
}

uint LowestYawPair(uint2 faces) {
    return min(min(YawPair(faces, 0u), YawPair(faces, 1u)),
               min(YawPair(faces, 2u), YawPair(faces, 3u)));
}

int SquaredGap(int3 gap) {
    return gap.x * gap.x + gap.y * gap.y + gap.z * gap.z;
}

bool WithinReachabilityBounds(int3 gap) {
    return all((uint3)abs(gap) < reachabilityRadius);
}

uint ReachabilityIndex(int3 gap, uint2 faces) {
    // Match JigsawReachability.Index. Swap tips to fold Y, then yaw XZ and the facings together.
    bool swapTips = gap.y < 0;
    int2 planar = swapTips ? -gap.xz : gap.xz;
    faces = swapTips ? faces.yx : faces;
    uint2 horizontal = (uint2)abs(planar);

    uint pair;
    if (all(planar == 0)) {
        pair = LowestYawPair(faces);
        if (gap.y == 0)
            pair = min(pair, LowestYawPair(faces.yx));
    } else {
        // The canonical quadrant includes its positive Z edge.
        bool lowerHalf = planar.y < 0 || (planar.y == 0 && planar.x > 0);
        uint yaw = lowerHalf ? (planar.x > 0 ? 3u : 2u) : (planar.x < 0 ? 1u : 0u);
        horizontal = (yaw & 1u) != 0u ? horizontal.yx : horizontal;
        pair = YawPair(faces, yaw);
        // On Y = 0, swapping tips leaves XZ unchanged after the opposite yaw.
        if (gap.y == 0)
            pair = min(pair, YawPair(faces.yx, (yaw + 2u) & 3u));
    }

    return ((pair * reachabilityRadius + horizontal.x) * reachabilityRadius + (uint)abs(gap.y))
        * reachabilityRadius + horizontal.y;
}

uint ReadRank(uint2 words, int3 gap, uint2 faces) {
    uint entry = ReachabilityIndex(gap, faces);
    uint word = words.x + (entry >> 3);
    if (word >= words.y)
        return 0u;

    // Match JigsawReachability.Bake: zero is unreachable, 15 is 14 pieces or more.
    return (_JigsawReachability[word] >> ((entry & 7u) * 4u)) & MAX_BAKED_RANK;
}

#endif
