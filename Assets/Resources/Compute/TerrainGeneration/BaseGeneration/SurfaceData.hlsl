#ifndef TERRAIN_SURFACE_DATA_INCLUDED
#define TERRAIN_SURFACE_DATA_INCLUDED

float SurfaceInfluenceMinimum;

float SurfaceDepthFactor(float groundHeight) {
    return -groundHeight / max(-SurfaceInfluenceMinimum, 1e-6);
}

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
