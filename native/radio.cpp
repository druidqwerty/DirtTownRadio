#include <windows.h>
#include <intrin.h>
#include <atomic>
#include <charconv>
#include <cstddef>
#include <cwchar>
#include <string>
#include <MinHook.h>
#include "launcher.hpp"
#include "nativelog.hpp"
#include "seat.hpp"
#include "steam.hpp"
#include "sync.hpp"

namespace radio {
namespace {
Addr image;
void (*render)();
Lane *shared;
Session session;
Lane media;
bool online;
std::atomic<bool> firstFrame{false};

std::string hex32(uint32_t value) {
    char buf[16]{};
    const auto res = std::to_chars(buf, buf + sizeof(buf), value, 16);
    if (res.ec != std::errc{}) return "0x0";
    return "0x" + std::string(buf, static_cast<size_t>(res.ptr - buf));
}

bool isDirtTownProcess() {
    wchar_t path[MAX_PATH]{};
    if (!GetModuleFileNameW(nullptr, path, MAX_PATH) || path[MAX_PATH - 1]) return false;
    auto name = wcsrchr(path, L'\\');
    return name && _wcsicmp(name + 1, L"dirttown.exe") == 0;
}

bool supportedBuild(std::string& mismatchReason) {
    image = reinterpret_cast<Addr>(GetModuleHandleW(nullptr));
    auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(image);
    auto nt = reinterpret_cast<const IMAGE_NT_HEADERS64*>(image + dos->e_lfanew);
    if (nt->FileHeader.TimeDateStamp != 0x6b2c327f || nt->OptionalHeader.SizeOfImage != 0x224f000) {
        mismatchReason = "unsupported build: PE ts=" + hex32(nt->FileHeader.TimeDateStamp) +
                         " size=" + hex32(nt->OptionalHeader.SizeOfImage);
        return false;
    }
    auto same = [](Addr rva, const char* s, size_t n) {
        return std::memcmp(reinterpret_cast<void*>(image + rva), s, n) == 0;
    };
    if (!same(0x182bd70, "\x41\x57\x41\x56\x41\x55\x41\x54\x55\x57\x56\x53\x48\x81\xec\xb8\x00\x00\x00", 19) ||
        !same(0x95bb86, "\xe8\xe5\x01\xed\x00\x48\x8b\xbc\x24\x10\x0e\x00\x00", 13) ||
        !same(0x950473, "\x48\x8d\x84\x24\x8f\xad\x01\x00", 8) ||
        !same(0x95b86d, "\x48\x8b\x84\x24\xc8\x07\x00\x00", 8)) {
        mismatchReason = "unsupported build: code signature mismatch";
        return false;
    }
    return true;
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
    media=readPlayer();
    const bool enabled=inWorld && media.magic==Magic && (media.flags&Enabled) && fresh(GetTickCount64(),media.stamp,850);
    if (online) steam_frame(enabled);
    session.begin(inWorld,enabled && online,online ? steam_role() : Role::Unknown,online ? steam_host() : 0);
    publish(session.project(inside,GetTickCount64(),online ? steam_peer_count() : 0u));
}
__declspec(noinline) void draw() {
    const auto caller=reinterpret_cast<Addr>(_ReturnAddress())-image;
    const auto rsp=reinterpret_cast<Addr>(_AddressOfReturnAddress())+sizeof(Addr);
    try {
        if (caller==0x95bb8b) {
            frame(true,readSeat(rsp));
            firstFrame.store(true,std::memory_order_release);
        } else if (caller==0x92a123 || caller==0x9a7613 || caller==0x9bfdc5) {
            frame(false,false);
            firstFrame.store(true,std::memory_order_release);
        }
        // An additional render pass for attachments is not a game-state change.
    } catch (...) { publish(Lane{}); }
    render();
}
DWORD WINAPI boot(void*) {
    if (!isDirtTownProcess()) return 0;
    logInit();
    std::string mismatchReason;
    if (!supportedBuild(mismatchReason)) {
        logLine(mismatchReason.c_str());
        return 0;
    }
    logLine("WINMM v0.3.0 boot");
    HMODULE self=nullptr;
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&boot),&self)) {
        logLine("GetModuleHandleExW pin failed");
        return 0;
    }
    wchar_t name[80]; swprintf_s(name,L"Local\\DirtTownRadio.v2.%lu",GetCurrentProcessId());
    auto map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(Lane)*2,name);
    const DWORD status=GetLastError();
    if (!map) {
        logLine("CreateFileMappingW failed");
        return 0;
    }
    if (status!=ERROR_ALREADY_EXISTS) shared=static_cast<Lane*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(Lane)*2));
    if (!shared) {
        CloseHandle(map);
        logLine("MapViewOfFile failed");
        return 0;
    }
    // Keep the section handle as well as the view for late-starting remotes.
    // Both belong to this pinned, process-lifetime module.
    if (MH_Initialize()!=MH_OK) {
        logLine("MH_Initialize failed");
        return 0;
    }
    if (MH_CreateHook(reinterpret_cast<void*>(image+0x182bd70),reinterpret_cast<void*>(&draw),
                      reinterpret_cast<void**>(&render))!=MH_OK) {
        logLine("MH_CreateHook failed");
        return 0;
    }
    for (int attempt=0; attempt<100 && !online; ++attempt) {
        online=steam_install();
        if (!online) Sleep(50);
    }
    if (online) {
        logLine("steam_install ok");
    } else {
        logLine("steam_install failed");
    }
    if (!online || MH_EnableHook(MH_ALL_HOOKS)!=MH_OK) {
        logLine(online ? "MH_EnableHook failed" : "adapter unavailable");
        OutputDebugStringW(L"DirtTownRadio: adapter unavailable");
        return 0;
    }
    logLine("adapter ready");
    OutputDebugStringW(L"DirtTownRadio: ready");
    for (int i=0; i<3000 && !firstFrame.load(std::memory_order_acquire); ++i) Sleep(100);
    if (firstFrame.load(std::memory_order_acquire)) {
        logLine("firstFrame observed");
        launchCompanion(self,GetCurrentProcessId());
    } else {
        logLine("firstFrame timeout");
    }
    return 0;
}
}
void on_disconnect(uint64_t peer) {
    session.disconnect(peer);
}
void on_packet(uint64_t from,const void* bytes,int size) {
    Wire w;
    if (decode(bytes,size,w)) session.packet(from,w,GetTickCount64(),media);
}
}
BOOL WINAPI DllMain(HMODULE mod,DWORD event,LPVOID) {
    if(event==DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(mod);
        if (auto thread=CreateThread(nullptr,0,radio::boot,nullptr,0,nullptr)) CloseHandle(thread);
    }
    return TRUE;
}
