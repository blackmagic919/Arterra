#ifndef JIGSAW_SOCKETS
#define JIGSAW_SOCKETS

#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/StructurePathTypes.hlsl"
#include "Assets/Resources/Compute/TerrainGeneration/Structures/StructureSystem/Helpers/SolveAnchorRotation.hlsl"

#define SOCKETS_PER_ANCHOR 6

StructuredBuffer<SystemStructure> _SystemStructures;
StructuredBuffer<StructurePort> _StructurePorts;
StructuredBuffer<uint> _PortAllowedSockets;
StructuredBuffer<PortSocketOption> _PortSocketOptions;
StructuredBuffer<SocketPortTransitions> _SocketPortAtlas;
StructuredBuffer<TransDeltas> _TransitionDeltasAtlas;

uint GetBaseFaceFromObjectFace(uint objectFace, uint rotMeta) {
    uint3 rot = GetRot(rotMeta);
    float3x3 rotMatrix = RotationLookupTable[rot.y][rot.x][rot.z];
    return DirToFaceIdx(mul(transpose(rotMatrix), FaceIdxToDir(objectFace)));
}

uint GetRotatedPortMask(uint basePorts, uint rotMeta) {
    uint3 rot = GetRot(rotMeta);
    float3x3 rotation = RotationLookupTable[rot.y][rot.x][rot.z];
    uint rotatedMask = 0u;
    [unroll]
    for (uint baseFace = 0u; baseFace < SOCKETS_PER_ANCHOR; baseFace++) {
        if ((basePorts & FaceBit(baseFace)) == 0u)
            continue;
        uint face = DirToFaceIdx(mul(rotation, FaceIdxToDir(baseFace)));
        rotatedMask |= FaceBit(face);
    }
    return rotatedMask;
}

uint GetBasePortIndex(uint sysStructIndex, uint baseFace) {
    return sysStructIndex * SOCKETS_PER_ANCHOR + baseFace;
}

uint GetSocketAtlasIndex(uint portIndex, int socketSystemId, uint inputFace) {
    uint sysStructIndex = portIndex / SOCKETS_PER_ANCHOR;
    return _SystemStructures[sysStructIndex].socketAtlasStart + (uint)socketSystemId * SOCKETS_PER_ANCHOR + inputFace;
}

int3 GetSocketPosition(int3 origin, uint structureIndex, uint rotMeta, uint portIndex) {
    uint3 size = _StructureSettings[structureIndex].size;
    StructurePort port = _StructurePorts[portIndex];

    uint3 rot = GetRot(rotMeta);
    float3x3 rotation = RotationLookupTable[rot.y][rot.x][rot.z];
    int3 length = (int3)mul(rotation, (float3)size);
    int3 socketOffset = (int3)mul(rotation, (float3)port.localSocket) - min(length, 0);
    return origin + socketOffset;
}

bool CanConnectPorts(uint currentPortIndex, uint currentObjectFace, uint nextPortIndex, uint nextObjectFace) {
    if (nextObjectFace != OppositeFace(currentObjectFace))
        return false;

    StructurePort nextPort = _StructurePorts[nextPortIndex];
    if (nextPort.socketSystemId < 0 || nextPort.socketSystemId >= 32)
        return false;

    uint allowedMask = _PortAllowedSockets[currentPortIndex * SOCKETS_PER_ANCHOR + currentObjectFace];
    return (allowedMask & (1u << (uint)nextPort.socketSystemId)) != 0u;
}

bool CanJoinPorts(uint port, uint face, uint otherPort, uint otherFace) {
    return CanConnectPorts(port, face, otherPort, otherFace)
        || CanConnectPorts(otherPort, otherFace, port, face);
}

WalkTip GetSocketTip(int3 origin, uint structureIndex, uint2 meta, uint face) {
    WalkTip tip;
    tip.port = GetBasePortIndex(meta.y, GetBaseFaceFromObjectFace(face, meta.x));
    tip.position = GetSocketPosition(origin, structureIndex, meta.x, tip.port);
    tip.face = face;
    return tip;
}

bool LoadTip(anchor source, uint face, out WalkTip tip) {
    tip = (WalkTip)0;
    if (source.state == -1)
        return false;

    uint2 meta = UnpackStct((uint)source.state);
    uint baseFace = GetBaseFaceFromObjectFace(face, meta.x);
    SystemStructure structure = _SystemStructures[meta.y];
    if ((structure.basePorts & FaceBit(baseFace)) == 0u)
        return false;

    tip.port = GetBasePortIndex(meta.y, baseFace);
    tip.position = GetSocketPosition(source.pos, structure.structureIndex, meta.x, tip.port);
    tip.face = face;
    return true;
}

#endif
