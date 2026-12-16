#include "Assets/Resources/Compute/TerrainGeneration/BaseGeneration/TerrainDensity.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructIDSettings.hlsl"

float atmoStrength;

// Match the structure writer's floored origin and inclusive sample extent.
float3 StructureCheckPosition(float3 origin, float3 size, float3x3 rotation, float3 offset)
{
    float3 rotatedExtent = mul(rotation, size - 1.0);
    return floor(origin) + mul(rotation, offset) - min(rotatedExtent, 0.0);
}

uint SampleTerrain(float3 position, bool useDistanceBand = true)
{
    float2x2 warpJacobian;
    float2 warpOffset = GetDomainWarpOffset2D(position.xz, majorWarpSampler, minorWarpSampler, warpJacobian);
    float erosion = GetNoise2D(position.xz, erosionSampler);
    float3 terrain = GetErodedNoise2DGradient(position.xz, erosion, warpOffset, warpJacobian, continentalSampler)
        * maxTerrainHeight;
    terrain.x += heightOffset;

    precise float2 gridPosition = position.xz * skipInc + sOffset.xz;
    float3 squash;
    float3 atmosphere;
    if (useDistanceBand && densityDistanceBand > 0) {
        squash = GetNoise2DGradient(gridPosition, squashSampler) * squashHeight;
        atmosphere = GetNoise2DGradient(gridPosition, atmosphereSampler);
    } else {
        squash = float3(GetNoise2D(position.xz, squashSampler) * squashHeight, 0, 0);
        atmosphere = float3(GetNoise2D(position.xz, atmosphereSampler), 0, 0);
    }

    float4 frequency = MapDensityNoise(SampleDensityNoise(position, caveFreqSampler, useDistanceBand), caveFreqSampler, useDistanceBand);
    float4 size = MapDensityNoise(SampleDensityNoise(position, caveSizeSampler, useDistanceBand), caveSizeSampler, useDistanceBand);
    float4 shape = MapDensityNoise(SampleDensityNoise(position, caveShapeSampler, useDistanceBand), caveShapeSampler, useDistanceBand);
    float4 cave = CaveDensity(position, frequency, size, shape, caveCoarseSampler, caveFineSampler, useDistanceBand);

    float actualHeight = position.y * skipInc + sOffset.y;
    float density = TerrainDensity(cave, ColumnDensityTerm(terrain), ColumnDensityTerm(squash),
        ColumnDensityTerm(atmosphere), actualHeight, IsoLevel, atmoStrength, useDistanceBand);
    float terrainHeight = terrain.x;
    float squashFactor = squash.x;

    uint mapInfo = (uint)round(density * 255.0f);
    mapInfo = mapInfo << 8 | mapInfo; //Set viscosity to density
    if(actualHeight > (terrainHeight - squashFactor) && actualHeight < waterHeight && density < IsoLevel)
        mapInfo = (mapInfo & 0xFFFF) | 0xFF; //set density to one
    
    return mapInfo;
}

bool InBounds(uint data, uint bounds) { 
    uint solid = (data >> 8) & 0xFF; //viscosity
    uint liquid = (data & 0xFF) - solid; //density - viscosity
    return liquid >= (bounds & 0xFF) && liquid <= ((bounds >> 8) & 0xFF) && solid >= ((bounds >> 16) & 0xFF) && solid <= ((bounds >> 24) & 0xFF); 
}
