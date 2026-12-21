#ifndef STRUCT_SOCKET_CONNECTION
#define STRUCT_SOCKET_CONNECTION
static const uint SOCKET_USED_MASK = 0x3Fu;

uint OppositeFace(uint face) {
    return (face + 3u) % 6u;
}

uint FaceBit(uint face) {
    return 1u << face;
}

#endif
