#pragma once
#include <cstdint>
#include <cstring>
namespace radio {
// Observation only. 0.2.0 staging5 d92831bb5c11 / AMD64. Call on the game thread.
using Addr=uintptr_t;
template<typename T> inline T field(Addr base, size_t offset) {
    T value{}; if(base) std::memcpy(&value,reinterpret_cast<const void*>(base+offset),sizeof(T)); return value;
}
inline Addr ptr(Addr base,size_t off) {return field<Addr>(base,off);}
inline int number(Addr base,size_t off) {return field<int32_t>(base,off);}
inline uint8_t byteAt(Addr base,size_t off) {return field<uint8_t>(base,off);}
inline bool driveable(Addr image,Addr machine) {
    if (!machine || byteAt(machine,0xa1)) return false;
    Addr vt=ptr(machine,0);
    if (vt<image || vt>=image+0x20aff00 || vt==image+0x1d1f2d0) return false;
    const Addr test=ptr(vt,0x38);
    if(test==image+0x1a38590) return true;
    return test==image+0x1a1cfe0 && byteAt(ptr(machine,0x1d70),0x510)==1;
}
inline bool passenger(Addr image,Addr machine,int slot) {
    if (slot<0 || slot>=32 || !driveable(image,machine)) return false;
    Addr kind=ptr(machine,0)-image, spec=ptr(machine,0x10a0);
    uint64_t count=0;
    if (kind==0x1d1cb60) count=field<uint32_t>(ptr(machine,0x1d70),0x528);
    if (kind==0x1d1e650) count=field<uint32_t>(spec,0x3f0);
    if (kind==0x1d1fe00) count=uint64_t(field<uint32_t>(spec,0x460))+field<uint32_t>(spec,0x448);
    return count<=32 && static_cast<uint64_t>(slot)<count;
}
inline bool seated(Addr image,Addr stack) {
    Addr game=ptr(stack,0x1890);
    if (!game || game!=((stack+0x1b7af)&~Addr(31)) || byteAt(stack,0xe10) || byteAt(stack,0xe11) ||
        byteAt(stack,0xe1f) || byteAt(stack,0xe22) || byteAt(stack,0xe2e) || byteAt(stack,0x26f0)) return false;
    if (number(game,0x11a50)!=2) return false;
    int p=number(game,0x11b14), a=number(game,0x11a4c);
    Addr machines=ptr(game,0x11820), count=ptr(game,0x11828), first=ptr(game,0x11750);
    if (!machines || !count || count>100000 || first>count || p<0 || p>=8 ||
        a<0 || static_cast<Addr>(a)>=count) return false;
    Addr current=ptr(machines,8ull*a);
    if(!current) return false;
    if (static_cast<Addr>(a)==first+p) {
        if (ptr(current,0)!=image+0x1d1f2d0) return false;
        int riding=number(current,0x1204);
        return riding>=0 && static_cast<Addr>(riding)<count &&
            passenger(image,ptr(machines,8ull*riding),number(current,0x1208));
    }
    Addr owners=ptr(game,0x11b18);
    return owners && static_cast<Addr>(a)<ptr(game,0x11b20) && ptr(game,0x11b20)<=ptr(game,0x11b28) &&
        number(owners,4ull*a)==p && driveable(image,current);
}
}
