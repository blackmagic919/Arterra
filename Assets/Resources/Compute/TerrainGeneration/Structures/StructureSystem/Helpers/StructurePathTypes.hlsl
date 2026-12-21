#ifndef STRUCTURE_PATH_TYPES
#define STRUCTURE_PATH_TYPES

#include "Assets/Resources/Compute/Utility/GetIndex.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureTypes.hlsl"

static const uint CAP_COORD_MASK = 0x1FFFFFFFu;
static const uint INVALID_PATH = 0xFFFFFFFFu;
static const uint STRUCT_INFO_DEPTH_MASK = 0x3Fu;
static const uint STRUCT_INFO_CAP_BIT = 1u << 6u;
static const uint STRUCT_INFO_PATH_SHIFT = 7u;
static const uint STRUCT_INFO_PATH_MASK = 0xFFFFFFu << STRUCT_INFO_PATH_SHIFT;
static const uint INVALID_OWNER_ID = 0xFFFFFFu;
static const uint CACHED_STRUCTURE = 1u << 31u;
static const uint CACHE_FINAL_PATH = 1u << 31u;
static const uint CULLED_ANCHOR = 1u << 12u;
static const uint CACHED_ANCHOR = 1u << 13u;
static const uint CACHED_CAP_SHIFT = 6u;
static const uint SOCKET_ALLOW_INTERSECTIONS = 1u;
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
    int2 capPlacements;
    int2 walkPlacements;
};

struct TransDeltas {
    int3 deltaPosition;
    int3 originDelta;
    int structMeta;
    int nextPort;
    uint faceInfo;
    uint socketFlags;
};

uint walkRoundCount;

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

uint WalkStateWord(uint index) {
    return index * (2u + walkRoundCount);
}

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

struct checkData {
    float3 position;
    uint bounds;
};

struct SystemStructure {
    uint structureIndex;
    uint basePorts;
    uint socketAtlasStart;
    uint anchorWeightEnd;
    uint socketFlags;
};

uint PackJigsawPlacementMeta(uint index, uint rotation, uint socketFlags) {
    uint flags = (socketFlags & SOCKET_ALLOW_INTERSECTIONS) != 0u ? STRUCTURE_ALLOW_INTERSECTIONS : 0u;
    return PackStctMeta(index, rotation) | flags;
}

struct anchor {
    int3 pos;
    int system;
    int state; // Packed structure and rotation, or -1 for an empty cell.
};

struct intermediateStructureData {
    structureData structure;
    uint info;
};

struct SocketCapSource {
    uint positionAndFace;
    uint owner;
    uint sourceIndex; // Anchor cell for an anchor cap, committed step for a path cap.
};

struct SocketCap {
    uint portOrCullDepth;
    SocketCapSource source;
};

struct WalkBinNode {
    int3 minBounds;
    int3 maxBounds;
    uint previous;
};

inline uint ConcatStct(uint rot, uint index) { return (rot << 24) | (index & 0xFFFFFFu); }
inline uint2 UnpackStct(uint stct) { return uint2((stct >> 24) & 0x3Fu, stct & 0xFFFFFFu); }
inline uint PackStructInfo(uint depth, bool isCap, uint ownerId) {
    uint owner = min(ownerId, INVALID_OWNER_ID);
    return (depth & STRUCT_INFO_DEPTH_MASK)
        | (owner << STRUCT_INFO_PATH_SHIFT)
        | (isCap ? STRUCT_INFO_CAP_BIT : 0u);
}

inline uint StructInfoDepth(uint info) { return info & STRUCT_INFO_DEPTH_MASK; }
inline bool StructInfoIsCap(uint info) { return (info & STRUCT_INFO_CAP_BIT) != 0u; }
inline uint StructInfoOwnerPath(uint info) { return (info & STRUCT_INFO_PATH_MASK) >> STRUCT_INFO_PATH_SHIFT; }

inline uint PackCapOwner(uint ownerPathId, uint parentDepth)
{
    uint owner = min(ownerPathId, INVALID_OWNER_ID);
    return owner | ((parentDepth & STRUCT_INFO_DEPTH_MASK) << 24u);
}

inline uint CapOwnerPath(uint packed) { return packed & 0xFFFFFFu; }
inline uint CapOwnerParentDepth(uint packed) { return (packed >> 24u) & STRUCT_INFO_DEPTH_MASK; }

int3 DecodeBatchCoord(uint flat, int sideLength)
{
    return coordFromIndexManual(flat, (uint)sideLength);
}

uint EncodeCoordFace(uint flatCoord, uint objectFace)
{
    return (flatCoord & CAP_COORD_MASK) | ((objectFace & 0x7u) << 29);
}

uint SocketCapFace(SocketCapSource source) {
    return source.positionAndFace >> 29u;
}

WalkTip DecodeSocketCap(SocketCap cap) {
    WalkTip tip;
    tip.port = cap.portOrCullDepth;
    tip.face = SocketCapFace(cap.source);
    tip.position = DecodeBatchCoord(cap.source.positionAndFace & CAP_COORD_MASK, numVoxelsPerChunk) + oCellOffset;
    return tip;
}

SocketCap MakeSocketCap(WalkTip tip, uint ownerPathId, uint parentDepth, uint sourceIndex) {
    SocketCap cap;
    cap.portOrCullDepth = tip.port;
    uint position = indexFromCoordManual(tip.position - oCellOffset, numVoxelsPerChunk);
    cap.source.positionAndFace = EncodeCoordFace(position, tip.face);
    cap.source.owner = PackCapOwner(ownerPathId, parentDepth);
    cap.source.sourceIndex = sourceIndex;
    return cap;
}

#endif
