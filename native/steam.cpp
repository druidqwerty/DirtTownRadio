#include "steam.hpp"
#include "nativelog.hpp"

#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <charconv>
#include <cstring>
#include <cwchar>
#include <string>
#include <string_view>

namespace radio {
namespace {
using Id = uint64_t;
using Handle = uint32_t;
using Text = std::string_view;
constexpr int channel = 0x44545232; // DTR2, separate from DTR1 and the game's socket lanes.
// k_nSteamNetworkingSend_Reliable | k_nSteamNetworkingSend_AutoRestartBrokenSession
constexpr int reliable = 8 | 32;
constexpr int connected = 3, ok = 1, maxBytes = 64;
constexpr unsigned capacity = 64;

// Public flat Steamworks 1.59 ABI on Win64. Keep the unused tails opaque; no
// SDK headers, import library, Steam initialization or second callback pump.
struct alignas(8) Identity { unsigned char raw[136]; };
struct alignas(8) Info { Identity remote; int64_t userData; Handle listener; unsigned char unused[1020]; };
struct alignas(8) Status { int state; unsigned char unused[1020]; };
static_assert(offsetof(Info, listener) == 144);
struct MessagePrefix { const void* data; int size; Handle connection; Identity peer; };
static_assert(sizeof(void*) == 8 && offsetof(MessagePrefix, peer) == 16);
struct Api {
    void* (*user)();
    Id (*self)(void*);
    Id (*id)(const Identity*);
    bool (*info)(void*, Handle, Info*);
    int (*status)(void*, Handle, Status*, int, void*);
    void* (*messages)();
    bool (*accept)(void*, const Identity*);
    bool (*close)(void*, const Identity*, int);
    int (*send)(void*, const Identity*, const void*, uint32_t, int, int);
    int (*receive)(void*, int, void**, int);
    void (*release)(void*);
} api{};

// Hooks only record successful lifecycle changes. Never inspect game traffic,
// alter the game's callbacks, or invoke external code while holding the lock.
struct Link { Handle handle; bool incoming; };
struct Observed {
    void* sockets{};
    Handle listener{};
    Link links[capacity]{};
    unsigned count{};
    bool overflow{};
    uint64_t revision{};
};
Observed observed;
SRWLOCK guard = SRWLOCK_INIT;
struct WriteLock {
    WriteLock() { AcquireSRWLockExclusive(&guard); }
    ~WriteLock() { ReleaseSRWLockExclusive(&guard); }
};
Observed snapshot() {
    AcquireSRWLockShared(&guard);
    const auto copy = observed;
    ReleaseSRWLockShared(&guard);
    return copy;
}
void track(void* sockets, Handle h, bool incoming) {
    if (!h) return;
    WriteLock lock;
    auto& s = observed;
    if (s.sockets && s.sockets != sockets) return;
    for (unsigned i = 0; i < s.count; ++i) if (s.links[i].handle == h) return;
    s.sockets = sockets;
    if (s.count == capacity) s.overflow = true;
    else s.links[s.count++] = {h, incoming};
    ++s.revision;
}
Handle (*origListen)(void*, int, int, const void*);
Handle (*origConnect)(void*, const Identity*, int, int, const void*);
int (*origAccept)(void*, Handle);
bool (*origClose)(void*, Handle, int, const char*, bool);
bool (*origStop)(void*, Handle);
Handle listenHook(void* sockets, int port, int n, const void* cfg) {
    const Handle h = origListen(sockets, port, n, cfg);
    if (h && port == 0) {
        WriteLock lock;
        if (observed.listener || (observed.sockets && observed.sockets != sockets)) observed.overflow = true;
        observed.sockets = sockets;
        observed.listener = h;
        ++observed.revision;
    }
    return h;
}
Handle connectHook(void* sockets, const Identity* peer, int port, int n, const void* cfg) {
    const Handle h = origConnect(sockets, peer, port, n, cfg);
    if (port == 0) track(sockets, h, false);
    return h;
}
int acceptHook(void* sockets, Handle h) {
    const int result = origAccept(sockets, h);
    if (result == ok) track(sockets, h, true);
    return result;
}
void changed(Observed& s) {
    if (!s.listener && !s.count) {
        s.sockets = nullptr;
        s.overflow = false;
    }
    ++s.revision;
}
bool closeHook(void* sockets, Handle h, int reason, const char* debug, bool linger) {
    if (!origClose(sockets, h, reason, debug, linger)) return false;
    WriteLock lock;
    auto& s = observed;
    if (s.sockets == sockets) for (unsigned i = 0; i < s.count; ++i) {
        if (s.links[i].handle != h) continue;
        s.links[i] = s.links[--s.count];
        changed(s);
        break;
    }
    return true;
}
bool stopHook(void* sockets, Handle h) {
    if (!origStop(sockets, h)) return false;
    WriteLock lock;
    auto& s = observed;
    if (sockets == s.sockets && h && h == s.listener) {
        // A guest's outbound connection to the host is not owned by its listener.
        s.listener = 0;
        unsigned kept = 0;
        for (unsigned i = 0; i < s.count; ++i)
            if (!s.links[i].incoming) s.links[kept++] = s.links[i];
        s.count = kept;
        changed(s);
    }
    return true;
}

// A socket may be open only to compare/fetch mods. A guest also opens a
// listener and establishes links to other guests. Require a completed join,
// and never promote a remaining peer when the real host disappears.
bool consume(Text& text, Text prefix) {
    if (text.substr(0, prefix.size()) != prefix) return false;
    text.remove_prefix(prefix.size());
    return true;
}
bool number(Text& text, Id& value) {
    if (text.empty()) return false;
    const auto p = std::from_chars(text.data(), text.data() + text.size(), value);
    if (p.ec != std::errc{} || !value) return false;
    text.remove_prefix(static_cast<size_t>(p.ptr - text.data()));
    return true;
}
struct Admission {
    Role role = Role::Unknown;
    Id host{}, players{};
    // The game logs the real HSteamNetConnection before its admission decision.
    // Keep a confirmed group, not a last-handle guess: two guests may join at
    // once, a third may be downloading mods, and player slots can be reused.
    struct Candidate { Handle handle{}; bool admitted{}; } candidates[capacity]{};
    unsigned count{};
    void connection(Handle h, bool ended) {
        for (unsigned i = 0; i < count; ++i) if (candidates[i].handle == h) {
            if (ended) candidates[i] = candidates[--count];
            return;
        }
        if (!ended && count < capacity) candidates[count++] = {h, false};
    }
    unsigned joined() const {
        unsigned n = 0;
        for (Id m = players; m; m &= m - 1) ++n;
        return n;
    }
    void reconcile() {
        if (joined() == count) for (unsigned i = 0; i < count; ++i) candidates[i].admitted = true;
    }
    bool admitted(Handle h) const {
        for (unsigned i = 0; i < count; ++i)
            if (candidates[i].handle == h) return candidates[i].admitted;
        return false;
    }
    // A transport gap is not a session exit. Preserve only the last confirmed
    // guest's host as a hint; it cannot authorize anything without a new
    // "back with the host" event and a live outgoing link to that exact ID.
    void disconnected() {
        if (role == Role::Host) *this = {};
        else if (role == Role::Guest) role = Role::Unknown;
    }
    void line(Text t) {
        if (!consume(t, "net: ")) return;
        Id id = 0, player = 0;
        if (consume(t, "hosting on Steam as ")) {
            *this = {};
            if (number(t, id) && t.empty()) { role = Role::Host; host = id; }
        } else if (consume(t, "joined ")) {
            *this = {};
            consume(t, "steam:");
            if (number(t, id) && consume(t, " as player ") && number(t, player) && consume(t, " in ")) {
                role = Role::Guest;
                host = id;
            }
        } else if (role == Role::Host && consume(t, "Steam connection ")) {
            if (number(t, id) && id <= UINT32_MAX) {
                if (consume(t, " sends at up to ")) connection(static_cast<Handle>(id), false);
                else if (t.find(", end reason ") != Text::npos) connection(static_cast<Handle>(id), true);
            }
        } else if (role == Role::Host && consume(t, "player ")) {
            if (t == "-1 left") reconcile();
            else if (number(t, player) && player < 64) {
                if (consume(t, " joined,") || consume(t, "'s reconnect agreed on ")) players |= Id{1} << player;
                else if (t == " left") players &= ~(Id{1} << player);
                else return;
                reconcile();
            }
        } else if (consume(t, "the link to the host dropped")) {
            if (role == Role::Guest) role = Role::Unknown;
        } else if (consume(t, "back with the host as player ")) {
            if (role == Role::Unknown && host && number(t, player)) role = Role::Guest;
        } else if (consume(t, "left the session") || consume(t, "the host is gone") ||
                   consume(t, "join refused:") || consume(t, "join given up") ||
                   consume(t, "the host was lost") || t.find(", the session is over") != Text::npos) {
            *this = {};
        }
    }
};

// Read only the current process's journal. Never scan historical logs. Reads
// use overlapped I/O, a single outstanding request, and bounded work per frame.
struct Journal {
    HANDLE file = INVALID_HANDLE_VALUE;
    OVERLAPPED operation{};
    uint64_t offset{}, nextOpen{};
    bool pending{}, dropping{}, backlog{};
    char chunk[65536]{}, line[1024]{};
    size_t used{};
    Admission state;
    bool open(Id self) {
        wchar_t root[MAX_PATH]{}, pattern[MAX_PATH]{}, path[MAX_PATH]{};
        const DWORD n = GetEnvironmentVariableW(L"APPDATA", root, MAX_PATH);
        if (!n || n >= MAX_PATH || _snwprintf_s(pattern, _TRUNCATE, L"%s\\Dirt Town\\%u\\log\\run.*.%lu.log",
            root, static_cast<unsigned>(self), GetCurrentProcessId()) < 0) return false;
        WIN32_FIND_DATAW entry{};
        HANDLE search = FindFirstFileW(pattern, &entry);
        if (search == INVALID_HANDLE_VALUE) return false;
        FILETIME created{}, exitTime{}, kernel{}, user{};
        const bool dated = GetProcessTimes(GetCurrentProcess(), &created, &exitTime, &kernel, &user) != FALSE;
        do {
            if (!dated || CompareFileTime(&entry.ftLastWriteTime, &created) < 0) continue;
            if (_snwprintf_s(path, _TRUNCATE, L"%s\\Dirt Town\\%u\\log\\%s", root, static_cast<unsigned>(self), entry.cFileName) < 0) break;
            file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                               nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
            if (file != INVALID_HANDLE_VALUE) break;
        } while (FindNextFileW(search, &entry));
        FindClose(search);
        return file != INVALID_HANDLE_VALUE;
    }
    void parse(const char* p, size_t size) {
        for (size_t i = 0; i < size; ++i) {
            const char c = p[i];
            if (c == '\n') {
                if (!dropping) state.line(Text(line, used));
                used = 0;
                dropping = false;
            } else if (c != '\r') {
                if (used < sizeof(line)) line[used++] = c;
                else dropping = true;
            }
        }
    }
    bool pump(Id self, uint64_t now) {
        if (file == INVALID_HANDLE_VALUE) {
            if (now < nextOpen) return false;
            nextOpen = now + 2000;
            if (!open(self)) return false;
        }
        DWORD got = 0;
        backlog = false;
        if (!pending) {
            operation = {};
            operation.Offset = static_cast<DWORD>(offset);
            operation.OffsetHigh = static_cast<DWORD>(offset >> 32);
            if (!ReadFile(file, chunk, sizeof(chunk), nullptr, &operation)) {
                const auto err = GetLastError();
                if (err != ERROR_IO_PENDING) return err == ERROR_HANDLE_EOF;
            }
        }
        if (!GetOverlappedResult(file, &operation, &got, FALSE)) {
            const auto err = GetLastError();
            pending = err == ERROR_IO_INCOMPLETE;
            return err == ERROR_HANDLE_EOF;
        }
        pending = false;
        parse(chunk, got);
        offset += got;
        backlog = got == sizeof(chunk);
        return !backlog;
    }
} journal;

struct Peer { Id id; Handle handle; Handle listener; Identity identity; };
struct Roster {
    Role role = Role::Offline;
    Id host{};
    uint64_t revision{};
    void* sockets{};
    Peer peers[capacity]{};
    unsigned count{};
    const Peer* find(Id id) const {
        for (unsigned i = 0; i < count; ++i) if (peers[i].id == id) return &peers[i];
        return nullptr;
    }
} roster;
bool live(void* sockets, Handle h, Peer& peer) {
    Status status{};
    Info info{};
    if (api.status(sockets, h, &status, 0, nullptr) != ok || status.state != connected ||
        !api.info(sockets, h, &info)) return false;
    peer = {api.id(&info.remote), h, info.listener, info.remote};
    return peer.id != 0;
}
Roster select(const Observed& s, const Admission& admission, Id self) {
    Roster r;
    r.revision = s.revision;
    r.sockets = s.sockets;
    if (!s.listener && !s.count) return r;
    r.role = Role::Unknown;
    if (!self || !admission.host || s.overflow) return r;
    const bool hosting = admission.role == Role::Host;
    if (hosting) {
        if (!s.listener || admission.host != self) return r;
        r.role = Role::Host;
        r.host = self;
    } else if (admission.role != Role::Guest || admission.host == self) return r;
    for (unsigned i = 0; i < s.count; ++i) {
        const Link& link = s.links[i];
        if (hosting != link.incoming || (hosting && !admission.admitted(link.handle))) continue;
        Peer peer{};
        if (!live(s.sockets, link.handle, peer) || peer.id == self) continue;
        if (peer.listener != (hosting ? s.listener : 0u)) continue;
        if (!hosting && peer.id != admission.host) continue;
        if (r.find(peer.id)) { r.count = 0; return r; }
        r.peers[r.count++] = peer;
    }
    if (hosting && r.count > admission.joined()) r.count = 0;
    if (!hosting && r.count == 1) { r.role = Role::Guest; r.host = admission.host; }
    return r;
}
void* transport{};
uint64_t refreshAt{};
bool installed{}, wasEnabled{};
const Peer* authorized(Id user) {
    if (!transport || !user) return nullptr;
    const auto* peer = roster.find(user);
    if (!peer || snapshot().revision != roster.revision) return nullptr;
    Peer current{};
    if (!live(roster.sockets, peer->handle, current) || current.id != user || current.listener != peer->listener) return nullptr;
    return peer;
}
void receive() {
    void* batch[16]{};
    const int count = api.receive(transport, channel, batch, 16);
    for (int i = 0; i < count && i < 16; ++i) {
        if (!batch[i]) continue;
        MessagePrefix m{};
        std::memcpy(&m, batch[i], sizeof(m));
        if (m.data && m.size > 0 && m.size <= maxBytes) {
            const Id from = api.id(&m.peer);
            if (authorized(from)) {
                try { on_packet(from, m.data, m.size); } catch (...) { /* never cross the frame ABI */ }
            }
        }
        api.release(batch[i]);
    }
}

const char* roleName(Role r) {
    switch (r) {
        case Role::Offline: return "Offline";
        case Role::Host: return "Host";
        case Role::Guest: return "Guest";
        default: return "Unknown";
    }
}

void updateRoster(const Roster& next, bool enabled) {
    const Role prevRole = roster.role;
    const unsigned prevCount = roster.count;
    void* nextTransport = enabled && next.count ? api.messages() : nullptr;
    if (transport) for (unsigned i = 0; i < roster.count; ++i) {
        const Peer& old = roster.peers[i];
        const auto* peer = next.find(old.id);
        if (transport != nextTransport || !peer || peer->handle != old.handle || next.role != roster.role) {
            // A new handle can replace the old one in a single frame, without
            // an intervening role/Steam ID change. Retire pending echoes too.
            on_disconnect(old.id);
            api.close(transport, &old.identity, channel);
        }
    }
    roster = next;
    transport = nextTransport;
    if (transport) for (unsigned i = 0; i < roster.count; ++i)
        api.accept(transport, &roster.peers[i].identity);
    if (next.role != prevRole || next.count != prevCount) {
        std::string msg = "steam: role ";
        msg += roleName(prevRole);
        msg += "->";
        msg += roleName(next.role);
        msg += " peers=";
        msg += std::to_string(next.count);
        msg += " host=";
        msg += maskSteamId(next.host);
        logLine(msg.c_str());
    }
}

template<class T> bool load(HMODULE module, const char* name, T& fn) {
    const FARPROC address = GetProcAddress(module, name);
    static_assert(sizeof(fn) == sizeof(address));
    std::memcpy(&fn, &address, sizeof(fn));
    return address != nullptr;
}
} // namespace

bool steam_install() {
    if (installed) return true;
    const HMODULE m = GetModuleHandleW(L"steam_api64.dll");
    if (!m || !load(m, "SteamAPI_SteamUser_v023", api.user) ||
        !load(m, "SteamAPI_ISteamUser_GetSteamID", api.self) ||
        !load(m, "SteamAPI_SteamNetworkingIdentity_GetSteamID64", api.id) ||
        !load(m, "SteamAPI_ISteamNetworkingSockets_GetConnectionInfo", api.info) ||
        !load(m, "SteamAPI_ISteamNetworkingSockets_GetConnectionRealTimeStatus", api.status) ||
        !load(m, "SteamAPI_SteamNetworkingMessages_SteamAPI_v002", api.messages) ||
        !load(m, "SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser", api.accept) ||
        !load(m, "SteamAPI_ISteamNetworkingMessages_CloseChannelWithUser", api.close) ||
        !load(m, "SteamAPI_ISteamNetworkingMessages_SendMessageToUser", api.send) ||
        !load(m, "SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel", api.receive) ||
        !load(m, "SteamAPI_SteamNetworkingMessage_t_Release", api.release)) return false;
    struct Hook { const char* name; void* detour; void* original; void* target; };
    Hook hooks[] = {
        {"SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P", reinterpret_cast<void*>(listenHook), &origListen, nullptr},
        {"SteamAPI_ISteamNetworkingSockets_ConnectP2P", reinterpret_cast<void*>(connectHook), &origConnect, nullptr},
        {"SteamAPI_ISteamNetworkingSockets_AcceptConnection", reinterpret_cast<void*>(acceptHook), &origAccept, nullptr},
        {"SteamAPI_ISteamNetworkingSockets_CloseConnection", reinterpret_cast<void*>(closeHook), &origClose, nullptr},
        {"SteamAPI_ISteamNetworkingSockets_CloseListenSocket", reinterpret_cast<void*>(stopHook), &origStop, nullptr}
    };
    // Steam's flat exports are folded together (e.g. AcceptConnection shares an
    // address with GetCurrentGameLanguage). Never detour these shared functions.
    // The supported game's five *named* imports have distinct adjacent slots.
    auto* image = reinterpret_cast<unsigned char*>(GetModuleHandleW(nullptr));
    auto** slots = reinterpret_cast<void**>(image + 0x220fe68);
    auto* names = reinterpret_cast<const uint64_t*>(image + 0x220e7d0);
    for (size_t i = 0; i < _countof(hooks); ++i) {
        auto& h = hooks[i];
        if (!names[i] || names[i] > 0x224f000 - 128 ||
            std::memcmp(image + names[i] + 2, h.name, std::strlen(h.name) + 1) != 0 ||
            !load(m, h.name, h.target) || slots[i] != h.target) return false;
        std::memcpy(h.original, &h.target, sizeof(h.target));
    }
    DWORD page = 0, ignored = 0;
    constexpr size_t span = _countof(hooks) * sizeof(void*);
    if (!VirtualProtect(slots, span, PAGE_READWRITE, &page)) return false;
    size_t done = 0;
    for (; done < _countof(hooks); ++done) {
        auto& h = hooks[done];
        if (InterlockedCompareExchangePointer(&slots[done], h.detour, h.target) != h.target) break;
    }
    if (done != _countof(hooks)) {
        while (done > 0) {
            --done;
            InterlockedCompareExchangePointer(&slots[done], hooks[done].target, hooks[done].detour);
        }
    }
    if (!VirtualProtect(slots, span, page, &ignored) || !done) return false;
    installed = true;
    return true;
}

Role steam_role() { return roster.role; }
uint64_t steam_host() { return roster.host; }
uint32_t steam_peer_count() { return static_cast<uint32_t>(roster.count); }
bool steam_send(uint64_t user, const void* data, int bytes) {
    if (!data || bytes <= 0 || bytes > maxBytes) return false;
    const auto* remote = authorized(user);
    return remote && api.send(transport, &remote->identity, data, static_cast<uint32_t>(bytes), reliable, channel) == ok;
}
void steam_frame(bool enabled) {
    if (!installed) return;
    const auto now = GetTickCount64();
    const auto s = snapshot();
    const bool active = s.listener || s.count;
    if (now >= refreshAt || enabled != wasEnabled || s.revision != roster.revision ||
        (active && (journal.pending || journal.backlog))) {
        refreshAt = now + 200;
        void* user = active ? api.user() : nullptr;
        const Id self = user ? api.self(user) : 0;
        if (!active) journal.state.disconnected();
        const bool ready = self && journal.pump(self, now);
        // An unfinished read is not evidence of a disconnect. Reuse only an
        // unchanged roster, and never retain permission across a socket change.
        if (self && journal.pending && s.revision == roster.revision) {
            if (!enabled && transport) updateRoster(roster, false);
        } else {
            updateRoster(select(s, ready ? journal.state : Admission{}, self), enabled);
        }
        wasEnabled = enabled;
    }
}
void steam_receive() {
    if (transport) receive();
}
} // namespace radio
