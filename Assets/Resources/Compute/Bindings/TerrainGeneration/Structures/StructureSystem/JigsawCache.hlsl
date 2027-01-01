#ifndef ARTERRA_JIGSAW_CACHE_BINDINGS
#define ARTERRA_JIGSAW_CACHE_BINDINGS

struct JigsawCacheRecord {
    int3 position;
    uint value;
};

RWStructuredBuffer<uint> jigsawCacheWords;

JigsawCacheRecord LoadJigsawCacheRecord(uint index) {
    uint word = index * 4u;
    JigsawCacheRecord value;
    value.position = asint(uint3(jigsawCacheWords[word], jigsawCacheWords[word + 1u], jigsawCacheWords[word + 2u]));
    value.value = jigsawCacheWords[word + 3u];
    return value;
}

void StoreJigsawCacheRecord(uint index, JigsawCacheRecord value) {
    uint word = index * 4u;
    jigsawCacheWords[word] = asuint(value.position.x);
    jigsawCacheWords[word + 1u] = asuint(value.position.y);
    jigsawCacheWords[word + 2u] = asuint(value.position.z);
    jigsawCacheWords[word + 3u] = value.value;
}

uint LoadJigsawCacheValue(uint index) {
    return jigsawCacheWords[index * 4u + 3u];
}

void StoreJigsawCacheValue(uint index, uint value) {
    jigsawCacheWords[index * 4u + 3u] = value;
}

void AddJigsawCacheCount(uint index, out uint previous) {
    InterlockedAdd(jigsawCacheWords[index * 4u + 3u], 1u, previous);
}

void OrJigsawCacheFlags(uint index, uint flags) { InterlockedOr(jigsawCacheWords[index * 4u + 1u], flags); }

void StoreJigsawCacheAnchorStatus(uint header, uint status) { jigsawCacheWords[header * 4u + 2u] = status; }

uint LoadJigsawCacheOwner(uint index) { return jigsawCacheWords[index]; }
void StoreJigsawCacheOwner(uint index, uint owner) { jigsawCacheWords[index] = owner; }

#endif
