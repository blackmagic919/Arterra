#include "Assets/Resources/Compute/Bindings/NonDynamic/TerrainGeneration/Structures/StructureSystem/JigsawCache.hlsl"

#if defined(DTYPE_BINDINGS) && !defined(ARTERRA_JIGSAW_CACHE_DYNAMIC)
#define ARTERRA_JIGSAW_CACHE_DYNAMIC

RWStructuredBuffer<JigsawCacheRecord> jigsawCache;
RWStructuredBuffer<uint> jigsawCacheOwners;

JigsawCacheRecord LoadJigsawCacheRecord(uint index) {
    return jigsawCache[index];
}

void StoreJigsawCacheRecord(uint index, JigsawCacheRecord value) {
    jigsawCache[index] = value;
}

uint LoadJigsawCacheValue(uint index) {
    return jigsawCache[index].value;
}

void StoreJigsawCacheValue(uint index, uint value) {
    jigsawCache[index].value = value;
}

void AddJigsawCacheCount(uint index, out uint previous) {
    InterlockedAdd(jigsawCache[index].value, 1u, previous);
}

void OrJigsawCacheFlags(uint index, uint flags) { InterlockedOr(jigsawCache[index].position.y, asint(flags)); }

uint LoadJigsawCacheOwner(uint index) { return jigsawCacheOwners[index]; }
void StoreJigsawCacheOwner(uint index, uint owner) { jigsawCacheOwners[index] = owner; }

#endif
