// BF4_BA uses EasyTier UDP sockets and Wintun. The upstream x64 executable
// also links the optional FakeTCP adapter API. This backend exposes zero
// capture adapters and always refuses to open, receive or send raw frames.
// Standalone x64 build from the VS developer prompt:
// cl /nologo /O2 /GS- /LD NoCapture.c /link /noentry /nodefaultlib /Brepro /out:Packet.dll
#define API __declspec(dllexport)
API int PacketGetAdapterNames(char *names, unsigned long *size) {
    if (size) *size=0;
    return 0;
}
API void *PacketOpenAdapter(const char *name) {return 0;}
API void PacketCloseAdapter(void *handle) {}
API void *PacketAllocatePacket(void) {return 0;}
API void PacketFreePacket(void *packet) {}
API void PacketInitPacket(void *packet, void *buffer, unsigned int length) {}
API int PacketSetBuff(void *handle, int size) {return 0;}
API int PacketSetMinToCopy(void *handle, int size) {return 0;}
API int PacketSetHwFilter(void *handle, unsigned long filter) {return 0;}
API int PacketReceivePacket(void *handle,void *packet,unsigned char sync) {return 0;}
API int PacketSendPacket(void *handle,void *packet,unsigned char sync) {return 0;}
