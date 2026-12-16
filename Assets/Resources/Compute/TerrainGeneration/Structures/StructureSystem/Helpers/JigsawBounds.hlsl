#ifndef JIGSAW_BOUNDS
#define JIGSAW_BOUNDS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/StructurePathTypes.hlsl"
#include "Assets/Resources/Compute/Utility/RotationTables.hlsl"

int3 StructureBoundsMax(int3 origin, uint structureIndex, uint rotationMeta) {
    uint3 size = _StructureSettings[structureIndex].size;
    uint3 rot = GetRot(rotationMeta);
    float3x3 rotation = RotationLookupTable[rot.y][rot.x][rot.z];
    int3 span = max(int3(abs(mul(rotation, (float3)size))), 1);
    return origin + span;
}

bool IntersectsAABB(int3 aMin, int3 aMax, int3 bMin, int3 bMax) {
    return all(aMin < bMax) && all(bMin < aMax);
}

#endif
