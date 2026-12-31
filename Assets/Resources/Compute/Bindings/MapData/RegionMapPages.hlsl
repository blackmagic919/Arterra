#ifndef ARTERRA_REGION_MAP_PAGES_INCLUDED
#define ARTERRA_REGION_MAP_PAGES_INCLUDED

#if defined(REGION_MAP_PAGED)
uint _RegionMapSlotsPerPage;
uint _RegionMapSlotWords;

// Individual SRVs keep the paged path compatible with shader model 5 targets.
StructuredBuffer<uint> _RegionMapPage0;
StructuredBuffer<uint> _RegionMapPage1;
StructuredBuffer<uint> _RegionMapPage2;
StructuredBuffer<uint> _RegionMapPage3;
StructuredBuffer<uint> _RegionMapPage4;
StructuredBuffer<uint> _RegionMapPage5;
StructuredBuffer<uint> _RegionMapPage6;
StructuredBuffer<uint> _RegionMapPage7;
StructuredBuffer<uint> _RegionMapPage8;
StructuredBuffer<uint> _RegionMapPage9;
StructuredBuffer<uint> _RegionMapPage10;
StructuredBuffer<uint> _RegionMapPage11;
StructuredBuffer<uint> _RegionMapPage12;
StructuredBuffer<uint> _RegionMapPage13;
StructuredBuffer<uint> _RegionMapPage14;
StructuredBuffer<uint> _RegionMapPage15;

uint RegionMapPage(uint address) {
    return (address - 1u) / _RegionMapSlotsPerPage;
}

uint RegionMapOffset(uint address) {
    return 1u + ((address - 1u) % _RegionMapSlotsPerPage) * _RegionMapSlotWords;
}

uint ReadRegionMapPage(uint page, uint offset) {
    switch (page) {
        case 0u: return _RegionMapPage0[offset];
        case 1u: return _RegionMapPage1[offset];
        case 2u: return _RegionMapPage2[offset];
        case 3u: return _RegionMapPage3[offset];
        case 4u: return _RegionMapPage4[offset];
        case 5u: return _RegionMapPage5[offset];
        case 6u: return _RegionMapPage6[offset];
        case 7u: return _RegionMapPage7[offset];
        case 8u: return _RegionMapPage8[offset];
        case 9u: return _RegionMapPage9[offset];
        case 10u: return _RegionMapPage10[offset];
        case 11u: return _RegionMapPage11[offset];
        case 12u: return _RegionMapPage12[offset];
        case 13u: return _RegionMapPage13[offset];
        case 14u: return _RegionMapPage14[offset];
        case 15u: return _RegionMapPage15[offset];
        default: return 0u;
    }
}

uint ReadRegionMapWord(uint address, uint word) {
    return ReadRegionMapPage(RegionMapPage(address), RegionMapOffset(address) + word);
}
#else
uint RegionMapOffset(uint address) {
    return address;
}
#endif

#endif
