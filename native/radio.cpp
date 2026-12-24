#include <windows.h>
#include <intrin.h>
#include <cstddef>
#include <cwchar>
#include <MinHook.h>
#include "seat.hpp"
#include "steam.hpp"
#include "sync.hpp"

namespace radio {
namespace {
Addr image;
void (*render)();
Lane *shared;
Station station;
Receiver receiver;
Lane media;
Tick clockNow;
bool online;
Role previous=Role::Unknown;
uint64_t previousHost=0;

bool supported() {
    wchar_t path[MAX_PATH]{};
    if (!GetModuleFileNameW(nullptr,path,MAX_PATH) || path[MAX_PATH-1]) return false;
    auto name=wcsrchr(path,L'\\');
    if (!name || _wcsicmp(name+1,L"dirttown.exe")) return false;
    image=reinterpret_cast<Addr>(GetModuleHandleW(nullptr));
    auto dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(image);
    auto nt=reinterpret_cast<const IMAGE_NT_HEADERS64*>(image+dos->e_lfanew);
    if (nt->FileHeader.TimeDateStamp!=0x6b2c327f || nt->OptionalHeader.SizeOfImage!=0x224f000) return false;
    auto same=[](Addr rva,const char* s,size_t n){return std::memcmp(reinterpret_cast<void*>(image+rva),s,n)==0;};
    return same(0x182bd70,"\x41\x57\x41\x56\x41\x55\x41\x54\x55\x57\x56\x53\x48\x81\xec\xb8\x00\x00\x00",19) &&
           same(0x95bb86,"\xe8\xe5\x01\xed\x00\x48\x8b\xbc\x24\x10\x0e\x00\x00",13) &&
           same(0x950473,"\x48\x8d\x84\x24\x8f\xad\x01\x00",8) &&
           same(0x95b86d,"\x48\x8b\x84\x24\xc8\x07\x00\x00",8);
}

// Only the reader of the snapshot touches pointers into the current game frame.
bool readSeat(Addr rsp) {
    __try { return seated(image,rsp); }
    __except(GetExceptionCode()==EXCEPTION_ACCESS_VIOLATION ? EXCEPTION_EXECUTE_HANDLER:EXCEPTION_CONTINUE_SEARCH) { return false; }
}

void publish(const Lane& data) {
    auto seq=reinterpret_cast<volatile LONG*>(&shared->seq);
    InterlockedIncrement(seq);
    std::memcpy(reinterpret_cast<char*>(shared)+4,reinterpret_cast<const char*>(&data)+4,sizeof(data)-4);
    InterlockedIncrement(seq);
}
Lane readPlayer() {
    auto seq=reinterpret_cast<volatile LONG*>(&shared[1].seq);
    const LONG before=*seq;
    MemoryBarrier();
    Lane snapshot=shared[1];
    MemoryBarrier();
    if ((before&1) || *seq!=before) return media; // previous snapshot still has a deadline
    return snapshot;
}
void frame(bool inWorld,bool inside) {
    clockNow=GetTickCount64();
    media=readPlayer();
    bool enabled=inWorld && media.magic==Magic && (media.flags&Enabled) && fresh(clockNow,media.stamp,850);
    if (online) steam_frame(enabled);
    Role role=online ? steam_role() : Role::Unknown;
    // A dropped host must never turn a guest into an independent station in this world.
    static bool guestWorld=false;
    if (!inWorld || role==Role::Host) guestWorld=false;
    else if (role==Role::Guest) guestWorld=true;
    else if (guestWorld && role==Role::Offline) role=Role::Unknown;
    const uint64_t host=online ? steam_host() : 0;
    if (!enabled || previous!=role || previousHost!=host) {
        station=Station{}; receiver=Receiver{}; previous=role; previousHost=host;
    }
    Lane data{}; data.magic=Magic; data.stamp=clockNow;
    data.role=static_cast<uint32_t>(inWorld ? role : Role::Unknown);
    if (inside) data.flags|=Inside;
    if (enabled && role==Role::Guest) {
        Wire ping;
        if (receiver.request(host,clockNow,inside,ping)) steam_send(host,&ping,sizeof(ping));
        receiver.project(clockNow,data);
    } else if (enabled && role==Role::Host && station.audible(clockNow)) data.flags|=Audience;
    publish(data);
}
__declspec(noinline) void draw() {
    const auto caller=reinterpret_cast<Addr>(_ReturnAddress())-image;
    const auto rsp=reinterpret_cast<Addr>(_AddressOfReturnAddress())+sizeof(Addr);
    try {
        if (caller==0x95bb8b) frame(true,readSeat(rsp));
        else if (caller==0x92a123 || caller==0x9a7613 || caller==0x9bfdc5) frame(false,false);
        // An additional render pass for attachments is not a game-state change.
    } catch (...) { publish(Lane{}); }
    render();
}
DWORD WINAPI boot(void*) {
    if (!supported()) return 0;
    HMODULE self=nullptr;
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&boot),&self)) return 0;
    wchar_t name[80]; swprintf_s(name,L"Local\\DirtTownRadio.v1.%lu",GetCurrentProcessId());
    auto map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(Lane)*2,name);
    const DWORD status=GetLastError();
    if (!map) return 0;
    if (status!=ERROR_ALREADY_EXISTS) shared=static_cast<Lane*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(Lane)*2));
    if (!shared) { CloseHandle(map); return 0; }
    // Keep the section handle as well as the view for late-starting remotes.
    // Both belong to this pinned, process-lifetime module.
    if (MH_Initialize()!=MH_OK) return 0;
    if (MH_CreateHook(reinterpret_cast<void*>(image+0x182bd70),reinterpret_cast<void*>(&draw),
                      reinterpret_cast<void**>(&render))!=MH_OK) return 0;
    online=steam_install();
    if (!online || MH_EnableHook(MH_ALL_HOOKS)!=MH_OK) { OutputDebugStringW(L"DirtTownRadio: adapter unavailable"); return 0; }
    OutputDebugStringW(L"DirtTownRadio: ready");
    return 0;
}
}
void on_packet(uint64_t from,const void* bytes,int size) {
    Wire w;
    if (!decode(bytes,size,w)) return;
    if (steam_role()==Role::Host) {
        Wire reply;
        if (station.answer(from,w,clockNow,media,reply)) steam_send(from,&reply,sizeof(reply));
    } else if (steam_role()==Role::Guest && steam_host()==from) receiver.take(from,w,clockNow);
}
}
BOOL WINAPI DllMain(HMODULE mod,DWORD event,LPVOID) {
    if(event==DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(mod);
        if (auto thread=CreateThread(nullptr,0,radio::boot,nullptr,0,nullptr)) CloseHandle(thread);
    }
    return TRUE;
}
