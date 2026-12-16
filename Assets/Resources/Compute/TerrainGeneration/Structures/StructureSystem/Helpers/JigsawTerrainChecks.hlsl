#ifndef JIGSAW_TERRAIN_CHECKS
#define JIGSAW_TERRAIN_CHECKS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/StructurePathTypes.hlsl"
#include "Assets/Resources/Compute/Utility/RotationTables.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/TerrainAnalyzer.hlsl"

StructuredBuffer<uint2> _StructureIndexes;
StructuredBuffer<checkData> _StructureChecks;

bool StructureFitsTerrain(uint structureIndex, uint rotation, int3 origin, bool useDistanceBand) {
    uint checkStart = _StructureIndexes[structureIndex].y;
    uint checkEnd = _StructureIndexes[structureIndex + 1u].y;
    if (checkStart == checkEnd)
        return true;

    uint3 rot = GetRot(rotation);
    float3x3 rotationMatrix = RotationLookupTable[rot.y][rot.x][rot.z];
    uint3 size = _StructureSettings[structureIndex].size;
    [loop]
    for (uint i = checkStart; i < checkEnd; i++) {
        checkData check = _StructureChecks[i];
        float3 position = StructureCheckPosition(origin, size, rotationMatrix, check.position);
        if (!InBounds(SampleTerrain(position, useDistanceBand), check.bounds))
            return false;
    }
    return true;
}

#endif
