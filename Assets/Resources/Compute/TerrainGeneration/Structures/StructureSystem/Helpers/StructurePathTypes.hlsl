#ifndef STRUCTURE_PATH_TYPES
#define STRUCTURE_PATH_TYPES

#include "Assets/Resources/Compute/Utility/GetIndex.hlsl"

static const uint CAP_COORD_MASK = 0x1FFFFFFFu;
static const uint INVALID_PATH = 0xFFFFFFFFu;
static const uint STRUCT_INFO_DEPTH_MASK = 0x3Fu;
static const uint STRUCT_INFO_CAP_BIT = 1u << 6u;
static const uint STRUCT_INFO_PATH_SHIFT = 7u;
static const uint STRUCT_INFO_PATH_MASK = 0xFFFFFFu << STRUCT_INFO_PATH_SHIFT;
static const uint STRUCT_INFO_PARENT_DEPTH_MASK = 0x3Fu;
static const uint INVALID_OWNER_ID = 0xFFFFFFu;
int numVoxelsPerChunk;
int oCellOffset;

struct sysInfo {
    float edgeFrequency;
    uint cullIsolatedAnchors;
    uint2 structures;
    uint2 reachabilityWords;
};

StructuredBuffer<sysInfo> _SystemInfo;

struct StructurePort {
    int socketSystemId;
    int3 localSocket;
    int2 sockets;
};

struct PortSocketOption {
    float chance;
    int socketSystemId;
};

struct SocketPortTransitions {
    int2 range;
};

struct TransDeltas {
    int3 deltaPosition;
    int3 originDelta;
    int structMeta;
    int nextPort;
    uint faceInfo;
};

#define WALK_ROUNDS 8

struct WalkTip {
    int3 position;
    uint port;
    uint face;
};

struct WalkRoute {
    WalkTip start;
    WalkTip end;
    uint2 reachabilityWords;
    uint seed;
};

struct WalkState {
    uint steps;
    uint connected;
};

struct WalkPathRecord {
    WalkState state;
    uint moves[WALK_ROUNDS];
};

struct WalkCandidate {
    uint rank;
    uint token;
    uint order;
};

struct WalkTerrainState {
    uint firstTipCandidate;
    uint secondTipCandidate;
    uint firstTipCount;
    uint secondTipCount;
    uint first;
    uint winner;
};

uint TransitionInputFace(TransDeltas move) {
    return move.faceInfo & 7u;
}

uint TransitionExitFace(TransDeltas move) {
    return (move.faceInfo >> 3) & 7u;
}

uint PlacementExitCount(TransDeltas move) {
    return move.faceInfo >> 6;
}

struct settings {
    uint3 size;
    int matSetStart;
    uint config;
};

StructuredBuffer<settings> _StructureSettings;

struct checkData {
    float3 position;
    uint bounds;
};

struct SystemStructure {
    uint structureIndex;
    uint basePorts;
    uint socketAtlasStart;
    uint anchorWeightEnd;
};

struct anchor {
    int3 pos;
    int system;
    int state; // Packed structure and rotation, or -1 for an empty cell.
};

struct structureData {
    float3 structurePos;
    uint meta;
};

struct intermediateStructureData {
    structureData structure;
    uint2 info;
};

struct BinNode {
    int prev;
    int structIndex;
};

struct WalkBinNode {
    int3 minBounds;
    int3 maxBounds;
    uint previous;
};

inline uint3 GetRot(uint meta) { return uint3((meta >> 2) & 0x3u, meta & 0x3u, (meta >> 4) & 0x3u); }
inline uint PackRot(uint3 rot) { return (rot.y & 0x3u) | ((rot.x & 0x3u) << 2) | ((rot.z & 0x3u) << 4); }
inline uint ConcatStct(uint rot, uint index) { return (rot << 24) | (index & 0xFFFFFFu); }
inline uint2 UnpackStct(uint stct) { return uint2((stct >> 24) & 0x3Fu, stct & 0xFFFFFFu); }
inline uint2 PackStructInfo(uint depth, bool isCap, uint ownerPathId, uint parentDepth)
{
    uint path = min(ownerPathId, INVALID_OWNER_ID);

    uint x = (depth & STRUCT_INFO_DEPTH_MASK)
        | ((path & 0xFFFFFFu) << STRUCT_INFO_PATH_SHIFT)
        | (isCap ? STRUCT_INFO_CAP_BIT : 0u);

    uint y = (parentDepth & STRUCT_INFO_PARENT_DEPTH_MASK);

    return uint2(x, y);
}

inline uint StructInfoDepth(uint2 info) { return info.x & STRUCT_INFO_DEPTH_MASK; }
inline bool StructInfoIsCap(uint2 info) { return (info.x & STRUCT_INFO_CAP_BIT) != 0u; }
inline uint StructInfoOwnerPath(uint2 info) { return (info.x & STRUCT_INFO_PATH_MASK) >> STRUCT_INFO_PATH_SHIFT; }
inline uint StructInfoParentDepth(uint2 info) { return info.y & STRUCT_INFO_PARENT_DEPTH_MASK; }

inline uint PackCapOwner(uint ownerPathId, uint parentDepth, bool hasParent)
{
    uint owner = min(ownerPathId, INVALID_OWNER_ID);
    return (owner & 0xFFFFFFu)
        | ((parentDepth & 0x3Fu) << 24u)
        | (hasParent ? (1u << 30u) : 0u);
}

inline uint CapOwnerPath(uint packed) { return packed & 0xFFFFFFu; }
inline uint CapOwnerParentDepth(uint packed) { return (packed >> 24u) & 0x3Fu; }
inline bool CapOwnerHasParent(uint packed) { return ((packed >> 30u) & 0x1u) != 0u; }

int3 DecodeBatchCoord(uint flat, int sideLength)
{
    return coordFromIndexManual(flat, (uint)sideLength);
}

uint EncodeCoordFace(uint flatCoord, uint objectFace)
{
    return (flatCoord & CAP_COORD_MASK) | ((objectFace & 0x7u) << 29);
}

void DecodeSocketCap(uint2 packed, out uint portIndex, out int3 localCoord, out uint objectFace) {
    portIndex = packed.x;
    objectFace = (packed.y >> 29) & 0x7u;
    localCoord = DecodeBatchCoord(packed.y & CAP_COORD_MASK, numVoxelsPerChunk) + oCellOffset;
}

uint3 MakeSocketCapMeta(uint portIndex, int3 socketPos, uint objectFace, uint ownerPathId, uint parentDepth, bool hasParent) {
    socketPos -= oCellOffset;
    return uint3(
        portIndex,
        EncodeCoordFace(indexFromCoordManual(socketPos, numVoxelsPerChunk), objectFace),
        PackCapOwner(ownerPathId, parentDepth, hasParent)
    );
}

#endif
