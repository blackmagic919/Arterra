#ifndef TERRAIN_SURFACE_DATA_INCLUDED
#define TERRAIN_SURFACE_DATA_INCLUDED

static const float SurfaceInfluenceMinimum = -6.0;

struct surfData {
    int biome;
    float terrain;
    float squash;
    float atmosphere;
    float InfMax;
    // Scalar fields keep the structured-buffer stride at 11 words on every backend.
    float terrainGradientX;
    float terrainGradientZ;
    float squashGradientX;
    float squashGradientZ;
    float atmosphereGradientX;
    float atmosphereGradientZ;
};

#endif
