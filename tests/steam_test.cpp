// Standalone offline simulation. No game, Steam client, or real hooks.
#include "../native/steam.cpp"
#include <cstdio>

extern "C" MH_STATUS WINAPI MH_CreateHook(LPVOID, LPVOID, LPVOID*) { return MH_ERROR_NOT_INITIALIZED; }
extern "C" MH_STATUS WINAPI MH_RemoveHook(LPVOID) { return MH_ERROR_NOT_INITIALIZED; }

#define CHECK(x) do { if (!(x)) { std::fprintf(stderr, "steam_test:%d: %s\n", __LINE__, #x); return 1; } } while (false)

namespace radio {
namespace {
constexpr Id local = 76561198000000001ull, leader = local + 1, friendId = local + 2;
int token, sent, accepted, closed, released, delivered;
Id deliveredBy;
Handle outHandle = 1;
struct Sim { Id id; int state; Handle listener; } links[8]{};
MessagePrefix input[8]{};
int queued;
Identity identity(Id id) { Identity result{}; std::memcpy(result.raw, &id, sizeof(id)); return result; }
Id readId(const Identity* id) { Id n{}; std::memcpy(&n, id->raw, sizeof(n)); return n; }
void setup() {
    api.id = readId;
    api.info = [](void*, Handle h, Info* result) {
        result->remote = identity(links[h].id);
        result->listener = links[h].listener;
        return true;
    };
    api.status = [](void*, Handle h, Status* result, int, void*) { result->state = links[h].state; return ok; };
    api.messages = []() -> void* { return &token; };
    api.accept = [](void*, const Identity*) { ++accepted; return true; };
    api.close = [](void*, const Identity*, int ch) { ++closed; return ch == channel; };
    api.send = [](void*, const Identity*, const void*, uint32_t, int flags, int ch) {
        ++sent;
        return flags == reliable && ch == channel ? ok : 0;
    };
    api.receive = [](void*, int ch, void** batch, int n) {
        if (ch != channel || n < queued) return 0;
        const int count = queued;
        for (int i = 0; i < count; ++i) batch[i] = &input[i];
        queued = 0;
        return count;
    };
    api.release = [](void*) { ++released; };
    origListen = [](void*, int, int, const void*) -> Handle { return 7; };
    origConnect = [](void*, const Identity*, int, int, const void*) -> Handle { return outHandle; };
    origAccept = [](void*, Handle h) { return h ? ok : 0; };
    origClose = [](void*, Handle, int, const char*, bool) { return true; };
    origStop = [](void*, Handle) { return true; };
}
void feed(Text line) { journal.parse(line.data(), line.size()); }
void sync(bool enabled = true) { updateRoster(select(snapshot(), journal.state, local), enabled); }
} // namespace
void on_packet(uint64_t from, const void*, int) { ++delivered; deliveredBy = from; }
int simulate() {
    setup();
    sync();
    CHECK(steam_role() == Role::Offline && !steam_host());
    listenHook(&token, 0, 0, nullptr);
    feed("net: hosting on Steam as 76561198");
    sync();
    CHECK(steam_role() == Role::Unknown);
    feed("000000001\r\nsteam: creating a lobby\n");
    sync();
    CHECK(steam_role() == Role::Host && steam_host() == local);
    links[1] = {friendId, connected, 7};
    acceptHook(&token, 1);
    feed("net: Steam connection 1 sends at up to 1024 KB/s\nnet: a joiner's mods differ from this game's, sent its 38 mod(s)\n");
    sync();
    CHECK(!accepted && !steam_send(friendId, &token, 4));
    feed("net: Steam connection 1 closed by the peer, end reason 1000: Application closed connection\nnet: player -1 left\n");
    closeHook(&token, 1, 0, nullptr, false);
    links[4] = {friendId, connected, 7};
    acceptHook(&token, 4);
    feed("net: Steam connection 4 sends at up to 1024 KB/s\nnet: player 1 joined, drives nothing\n");
    sync(false);
    CHECK(steam_role() == Role::Host && !accepted && !steam_send(friendId, &token, 4));
    sync();
    CHECK(accepted == 1 && steam_send(friendId, &token, 4) && sent == 1);
    CHECK(!steam_send(leader, &token, 4) && !steam_send(friendId, &token, 65));
    links[2] = {leader, connected, 7};
    acceptHook(&token, 2);
    CHECK(!steam_send(friendId, &token, 4)); // revision changed before next frame
    feed("net: Steam connection 2 sends at up to 1024 KB/s\n");
    sync();
    CHECK(!steam_send(leader, &token, 4)); // still comparing mods
    CHECK(steam_send(friendId, &token, 4)); // existing listeners are not interrupted
    feed("net: player 2 joined, drives nothing\n");
    sync();
    CHECK(roster.count == 2 && steam_send(leader, &token, 4));
    feed("net: Steam connection 4 closed by the peer, end reason 1000: Application closed connection\nnet: player 1 left\n");
    closeHook(&token, 4, 0, nullptr, false);
    sync();
    CHECK(roster.count == 1 && !steam_send(friendId, &token, 4));
    stopHook(&token, 7);
    sync();
    CHECK(steam_role() == Role::Offline && closed >= 2);
    feed("net: left the session, 0.00 s to send what was queued\n");
    links[1] = {leader, connected, 0};
    connectHook(&token, nullptr, 0, 0, nullptr);
    listenHook(&token, 0, 0, nullptr); // guest, not a host
    links[3] = {friendId, connected, 0};
    outHandle = 3;
    connectHook(&token, nullptr, 0, 0, nullptr);
    feed("net: connected to 76561198000000002 in 1.15 s\n");
    sync();
    CHECK(steam_role() == Role::Unknown);
    feed("net: joined 76561198000000002 as player 2 in 1.23 s, site 'Hill'\n");
    sync();
    CHECK(steam_role() == Role::Guest && steam_host() == leader && roster.count == 1);
    CHECK(steam_send(leader, &token, 4) && !steam_send(friendId, &token, 4));
    input[0] = {&token, 4, 0, identity(leader)};
    input[1] = {&token, 4, 0, identity(friendId)};
    input[2] = {&token, 65, 0, identity(leader)};
    input[3] = {nullptr, 1, 0, identity(leader)};
    queued = 4;
    receive();
    CHECK(delivered == 1 && deliveredBy == leader && released == 4);
    links[1].state = 4;
    CHECK(!steam_send(leader, &token, 4));
    feed("net: the link to the host dropped at tick 42, reconnecting\n");
    sync();
    CHECK(steam_role() == Role::Unknown && !steam_host());
    links[1].state = connected;
    feed("net: back with the host as player 2 after 0.5 s and 1 attempt(s)\n");
    sync();
    CHECK(steam_role() == Role::Guest);
    closeHook(&token, 1, 0, nullptr, false);
    sync();
    CHECK(!steam_host() && !steam_send(friendId, &token, 4));
    stopHook(&token, 7);
    sync();
    CHECK(steam_role() == Role::Offline && !steam_host());
    std::puts("Steam lifecycle, role, admission and transport: PASS");
    return 0;
}
} // namespace radio
int main() { return radio::simulate(); }
