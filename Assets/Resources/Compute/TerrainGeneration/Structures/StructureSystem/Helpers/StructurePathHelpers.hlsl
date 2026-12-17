#ifndef STRUCTURE_PATH_HELPERS
#define STRUCTURE_PATH_HELPERS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/JigsawSockets.hlsl"
#include "Assets/Resources/Compute/Bindings/Dynamic/TerrainGeneration/Structures/StructureSystem/JigsawWorkspace.hlsl"
#include "Assets/Resources/Compute/Utility/Random.hlsl"
#include "Assets/Resources/Compute/Utility/PerlinNoiseSampler.hlsl"

// Atlas indices are signed ints on the host, leaving the high bit free for the tip.
static const uint END_TIP = 0x80000000u;

int ChooseSocketOption(int2 options, uint seed) {
    for (int i = 0; i < options.y - options.x; i++) {
        float chance = _PortSocketOptions[options.x + i].chance;
        if (RandomFloat(seed ^ ((uint)(i + 1) * 0x9E3779B9u)) < saturate(chance))
            return i;
    }
    return -1;
}

bool LoadRoute(uint3 connection, uint anchorStart, out WalkRoute route) {
    route = (WalkRoute)0;
    uint2 faces = GetFaceDirs(connection.z);
    anchor a = LoadAnchors(anchorStart + connection.x);
    anchor b = LoadAnchors(anchorStart + connection.y);
    if (a.system < 0 || a.system != b.system ||
        !LoadTip(a, faces.x, route.start) || !LoadTip(b, faces.y, route.end))
        return false;

    route.reachabilityWords = _SystemInfo[a.system].reachabilityWords;
    route.seed = Random(route.start.position + (int3)sOffset) ^ Random(route.end.position + (int3)sOffset);
    return true;
}

TransDeltas LoadTransition(uint token) {
    return _TransitionDeltasAtlas[token & ~END_TIP];
}

#endif
