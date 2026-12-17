#ifndef STRUCTID_SETTINGS
#define STRUCTID_SETTINGS

#include "Assets/Resources/Compute/TerrainGeneration/BaseGeneration/SurfaceData.hlsl"

//Biome 
uint continentalSampler;
uint erosionSampler;
uint majorWarpSampler;
uint minorWarpSampler;
uint squashSampler;
uint InfHeightSampler;
uint atmosphereSampler;

uint caveFreqSampler;
uint caveSizeSampler;
uint caveShapeSampler;
uint caveCoarseSampler;
uint caveFineSampler;

//Terrain
float IsoLevel;
float heightSFalloff;
float maxInfluenceHeight;
float maxTerrainHeight;
float squashHeight;
float heightOffset;
float waterHeight;

#endif
