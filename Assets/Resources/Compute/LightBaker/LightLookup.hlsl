#ifndef LBLOOKUP
#define LBLOOKUP

#include "Assets/Resources/Compute/Bindings/Utility/ChunkAddress.hlsl"

const static int3 dp[6] = {
    {1,0,0}, {-1,0,0}, 
    {0,1,0}, {0,-1,0}, 
    {0,0,1}, {0,0,-1}
};

const static int3x2 dNA[3] = {
    {0, 0, 1, 0, 0, 1},
    {1, 0, 0, 0, 0, 1},
    {1, 0, 0, 1, 0, 0}
};

//Information stored for every material
struct AtmosphericData{
    float3 inScatterCoeffs;
    float3 absorptionCoeffs;
    uint LightIntensity; 
    //Divided SolidLight: r -> 0x1F, g -> 0x3E, b -> 0x7C00,
    //Liquid-Gas Light: LightIntensity >> 16 & 0x7FFF
};

StructuredBuffer<AtmosphericData> _MatAtmosphericData; 
RWStructuredBuffer<uint> _MemoryBuffer;

RWStructuredBuffer<uint4> DirtySubChunks;
uint3 bCOUNT; //x -> Dirty, y -> CurrentShadow, z -> CurrentObject
uint3 bSTART;
uint QueueSize;
int mapChunkSize;
int subChunksAxis;

uint chunkLMOffset; //Light Map
uint chunkLHOffset; //Light Hash
uint subChunkSize;
uint IsoLevel;
int3 lightCacheMin;

// Compact maps extend with the viewer; full maps keep the first registered cell.
bool compactLightCache;
int3 LightKey(int3 origin, int3 registeredCell){
    return compactLightCache ? origin : registeredCell;
}

uint4 LightRequest(int3 key, uint skip, uint subIndex){
    return uint4(asuint(key), (skip << 24) | subIndex);
}

int3 LightOrigin(CInfo info, int3 cell){
    int3 offset = int3(info.offset >> 24, (info.offset >> 16) & 255u, (info.offset >> 8) & 255u);
    return cell - offset * int(info.offset & 255u) / mapChunkSize;
}

CInfo LoadLightHandle(uint hash, out CInfo queued){
    CInfo info = LoadChunkAddress(hash);
    int3 registeredCell = info.CCoord;
    int3 cell = compactLightCache ? max(registeredCell, lightCacheMin) : registeredCell;
    info.CCoord = LightOrigin(info, cell);
    queued = info;
    queued.CCoord = LightKey(info.CCoord, registeredCell);
    return info;
}

bool IsInShadowDirect(uint3 SamplePointMS, uint address){
    uint index = indexFromCoord(SamplePointMS);
    uint pAddress = address + index;
    uint mInfo = _MemoryBuffer[pAddress];
    if((mInfo >> 8 & 0xFF) >= IsoLevel) return 1; //Don't recieve light if underground
    else {
    pAddress = address + chunkLMOffset + index / 2;
    return (_MemoryBuffer[pAddress] >> ((index % 2) * 16 + 15)) & 0x1;
}}

uint SampleLuminDirect(uint3 SamplePointMS, uint address){
    uint index = indexFromCoord(SamplePointMS);
    address = address + chunkLMOffset + index / 2;
    return (_MemoryBuffer[address] >> ((index % 2) * 16)) & 0x7FFF;
}

uint2 SampleRawLightAndDensity(int3 MCoord, uint address){
    uint voxel = _MemoryBuffer[address + indexFromCoord(MCoord)];
    uint material = (voxel >> 16) & 0x7FFFu;
    uint solidDensity = (voxel >> 8) & 0xFFu;
    uint packedLight = _MatAtmosphericData[material].LightIntensity;

    float density = 0xFFu;
    if (solidDensity < IsoLevel) {
        packedLight >>= 16;
        if((packedLight & 0x8000u) != 0) 
            density = (voxel & 0xFFu) - solidDensity;
    } else if ((packedLight & 0x8000u) != 0) density = solidDensity;
    packedLight &= 0x7FFFu;

    return uint2(packedLight, density);
}

uint3 SampleBaseLight(int3 MCoord, uint address){
    uint2 lightAndDensity = SampleRawLightAndDensity(MCoord, address);
    uint packedLight = lightAndDensity.x;
    uint3 rgb = uint3(packedLight, packedLight >> 5, packedLight >> 10) & 0x1Fu;
    return rgb * (lightAndDensity.y - IsoLevel) / (0xFFu - IsoLevel);
}

uint SampleLumin(int3 SamplePointMS, CInfo cHandle){
    //If underground return 0
    if(any(SamplePointMS < 0 || SamplePointMS >= (int)numPointsPerAxis)){
        //Convert from MapSpace to GridSpace
        int3 SampleGS = SamplePointMS * (cHandle.offset & 0xFF) + cHandle.CCoord * mapChunkSize;
        SamplePointMS = ((SampleGS % mapChunkSize) + mapChunkSize) % mapChunkSize;
        int3 CCoord = (SampleGS - SamplePointMS) / mapChunkSize;
        cHandle = LoadChunkAddress(HashCoord(CCoord));
        if(!Contains(cHandle, CCoord)) return 0;
        SamplePointMS /= (cHandle.offset & 0xFF);
        SamplePointMS.x += (cHandle.offset >> 24) & 0xFF;
        SamplePointMS.y += (cHandle.offset >> 16) & 0xFF;
        SamplePointMS.z += (cHandle.offset >> 8) & 0xFF;
    }

    if(cHandle.address == 0) return 0;
    else return SampleLuminDirect(SamplePointMS, cHandle.address);
}

bool IsInShadow(int3 SamplePointMS, CInfo cHandle){
    //If underground return 0
    if(any(SamplePointMS < 0 || SamplePointMS >= (int)numPointsPerAxis)){
        //Convert from MapSpace to GridSpace
        int3 SampleGS = SamplePointMS * (cHandle.offset & 0xFF) + cHandle.CCoord * mapChunkSize;
        SamplePointMS = ((SampleGS % mapChunkSize) + mapChunkSize) % mapChunkSize;
        int3 CCoord = (SampleGS - SamplePointMS) / mapChunkSize;
        cHandle = LoadChunkAddress(HashCoord(CCoord));
        //IMPORTANT: If above chunk doesn't exist, it is not in shadow
        if(!Contains(cHandle, CCoord)) return 0;
        SamplePointMS /= (cHandle.offset & 0xFF);
        SamplePointMS.x += (cHandle.offset >> 24) & 0xFF;
        SamplePointMS.y += (cHandle.offset >> 16) & 0xFF;
        SamplePointMS.z += (cHandle.offset >> 8) & 0xFF;
    }

    if(cHandle.address == 0) return 0;
    else return IsInShadowDirect(SamplePointMS, cHandle.address);
}

void AddDirtySubchunk(CInfo cHandle, int3 SCoord, uint HashInd){
    //Add the subchunk to the dirty list
    uint SIndex = indexFromCoordManual(SCoord, subChunksAxis);
    uint addr = cHandle.address + chunkLHOffset + SIndex / 4;

    uint value; uint shift = ((SIndex % 4) * 8);
    InterlockedOr(_MemoryBuffer[addr], HashInd << shift, value);
    if((value >> shift) & HashInd) return;
    //Add to the dirty list
    InterlockedAdd(DirtySubChunks[bCOUNT.x].y, 1, value);
    uint ind = bSTART.x + ((value + DirtySubChunks[bCOUNT.x].x) % QueueSize);

    DirtySubChunks[ind] = LightRequest(cHandle.CCoord, cHandle.offset & 255u, SIndex);
}

void AddDirtyNeighboringChunkSubChunks(int3 CCoord, int3 SCoord, int skipInc, uint cxt){
    //In case the adjacent subchunk is outside the chunk
    //scales subchunks to absolute subchunk coordinates
    int dir = cxt & 0xFF;
    SCoord = SCoord * skipInc + CCoord * subChunksAxis;
    //If going upwards, add skipInc, else subtract just 1 
    SCoord += dp[dir] * ((dir % 2) == 0 ? skipInc : 1);

    CCoord = ((SCoord % subChunksAxis) + subChunksAxis) % subChunksAxis;
    CCoord = (SCoord - CCoord) / subChunksAxis;
    CInfo nHandle = LoadChunkAddress(HashCoord(CCoord));

    if(!Contains(nHandle, CCoord)) return;
    //Note: nHandle.CCoord is coord of the origin of the actual chunk
    //While CCoord is the CCoord of a chunk possibly with the actual adjacent chunk
    nHandle.CCoord = LightKey(LightOrigin(nHandle, CCoord), nHandle.CCoord);
    int nSkip = int(nHandle.offset & 255u);
    SCoord = (SCoord - (((SCoord % nSkip) + nSkip) % nSkip)) / nSkip;  //takes floor of the division
    SCoord = ((SCoord % subChunksAxis) + subChunksAxis) % subChunksAxis;

    nSkip = max(skipInc / nSkip, 1);
    for(uint k = 0; k < nSkip * nSkip; k++){
        int2 dSC = int2(k / nSkip, k % nSkip);
        int3 nSC = clamp(SCoord + mul(dNA[dir/2], dSC), 0, subChunksAxis-1);
        AddDirtySubchunk(nHandle, nSC, (cxt >> 8) & 0xFF);
    }
}

bool IsNeighborPropogating(int3 CCoord, int3 SCoord, int skipInc){
    for(int j = 0; j < 6; j++){
        int3 nSCoord = SCoord + dp[j];
        nSCoord = nSCoord * skipInc + CCoord * subChunksAxis; 
        int3 nCCoord = ((nSCoord % subChunksAxis) + subChunksAxis) % subChunksAxis;
        nCCoord = (nSCoord - nCCoord) / subChunksAxis;
        CInfo nHandle = LoadChunkAddress(HashCoord(nCCoord));
        if(!Contains(nHandle, nCCoord)) continue;

        int nSkip = int(nHandle.offset & 255u);
        nSCoord = (nSCoord - (((nSCoord % nSkip) + nSkip) % nSkip)) / nSkip; 
        nSCoord = ((nSCoord % subChunksAxis) + subChunksAxis) % subChunksAxis;

        nSkip = max(skipInc / nSkip, 1);
        for(uint k = 0; k < nSkip * nSkip; k++){
            int2 dSC = int2(k / nSkip, k % nSkip);
            int3 nSC = clamp(nSCoord + mul(dNA[j >> 1], dSC), 0, subChunksAxis-1);
            uint SIndex = indexFromCoordManual(nSC, subChunksAxis);
            uint heapInfo = _MemoryBuffer[nHandle.address + chunkLHOffset + SIndex / 4];
            heapInfo >>= ((SIndex % 4) * 8);
            // xor 0x1 to get the opposite direction
            heapInfo = (heapInfo >> (j ^ 0x1)) & 0x1;
            if(heapInfo) return true;
        }
    }
    return false;
}

#endif
