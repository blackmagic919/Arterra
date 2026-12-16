#ifndef SOLVE_ANCHOR_ROT
#define SOLVE_ANCHOR_ROT
#include "Assets/Resources/Compute/Utility/RotationTables.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/SocketConnector.hlsl"

//Rotation around y, x, and z axis respectively
inline bool HadRandYRot(uint config) { return (config & 0x1) != 0; }
inline bool HadRandXRot(uint config) { return (config & 0x2) != 0; }
inline bool HadRandZRot(uint config) { return (config & 0x4) != 0; }
inline bool IsEnhanced(uint config) { return (config & 0x8) != 0; }

// Decode a rotated unit axis direction (one nonzero component of ±1) to a face index.
// axis + sign*3: axis in {0,1,2} for X/Y/Z, sign in {0=neg,1=pos}
uint DirToFaceIdx(float3 d) {
    float3 a = abs(d);
    uint axis = (a.y > a.x) ? ((a.z > a.y) ? 2u : 1u) : ((a.z > a.x) ? 2u : 0u);
    uint sgn = (d[axis] > 0.0) ? 1u : 0u;
    return axis + sgn * 3u;
}

float3 FaceIdxToDir(uint face) {
    uint axis = face % 3u;
    float sgn = (face / 3u) == 0u ? -1.0 : 1.0;
    return float3(axis == 0u, axis == 1u, axis == 2u) * sgn;
}

#endif
