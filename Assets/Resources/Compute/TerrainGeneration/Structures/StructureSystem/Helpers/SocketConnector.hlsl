#ifndef STRUCT_SOCKET_CONNECTION
#define STRUCT_SOCKET_CONNECTION
static const uint SOCKET_USED_MASK = 0x3Fu;

inline uint2 GetFaceDirs(uint data) { return uint2(data & 0x7u, (data >> 3u) & 0x7u); }
inline uint PackFaceDirs(uint2 dirs) { return (dirs.y << 3u) | (dirs.x & 0x7u); }

uint OppositeFace(uint face) {
    return (face + 3u) % 6u;
}

uint FaceBit(uint face) {
    return 1u << face;
}

#endif
