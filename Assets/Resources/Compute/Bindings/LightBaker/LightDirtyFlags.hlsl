#ifndef ARTERRA_LIGHT_DIRTY_FLAGS_INCLUDED
#define ARTERRA_LIGHT_DIRTY_FLAGS_INCLUDED

RWStructuredBuffer<uint> _MemoryBuffer;

#if defined(REGION_MAP_PAGED)
RWStructuredBuffer<uint> _LightDirtyFlags;
uint _LightHashWords;
#define LightDirtyWord(address, word) _LightDirtyFlags[((address) - 1u) * _LightHashWords + (word)]
#else
uint chunkLHOffset;
#define LightDirtyWord(address, word) _MemoryBuffer[(address) + chunkLHOffset + (word)]
#endif

#endif
