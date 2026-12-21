#ifndef REGULAR_CACHE_REQUEST
#define REGULAR_CACHE_REQUEST

struct RegularCacheRequest {
    uint slot;
    uint lowestLoDPlusOne;
    uint writeFromLoDPlusOne;
    uint requestedLoDPlusOne;
};

StructuredBuffer<RegularCacheRequest> _RegularCacheRequests;

#endif
