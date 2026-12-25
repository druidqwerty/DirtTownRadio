// Standalone offline simulation. No game, Steam client, or real hooks.
#include "../native/steam.cpp"
#include "../native/sync.hpp"
#include <cstdio>

#define CHECK(x) do { if (!(x)) { std::fprintf(stderr, "steam_test:%d: %s\n", __LINE__, #x); return 1; } } while (false)

namespace radio {
namespace {
constexpr Id local = 76561198000000001ull, leader = local + 1, friendId = local + 2;
int token, sent, accepted, closed, released, delivered;
Id deliveredBy;
Session session;
Lane media;
Wire lastSent;
Tick testTick=5000;
bool canClose=true, canStop=true;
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
    api.send = [](void*, const Identity*, const void* bytes, uint32_t size, int flags, int ch) {
        ++sent;
        if (size==sizeof(Wire)) std::memcpy(&lastSent,bytes,sizeof(Wire));
        return flags == (8 | 32) && ch == 0x44545232 ? ok : 0;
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
    origClose = [](void*, Handle, int, const char*, bool) { return canClose; };
    origStop = [](void*, Handle) { return canStop; };
}
void feed(Text line) { journal.parse(line.data(), line.size()); }
void sync(bool enabled = true) { updateRoster(select(snapshot(), journal.state, local), enabled); }
void enqueue(Id from,const Wire& w) {
    input[0]={&w,sizeof(w),0,identity(from)};
    queued=1;
}
void offlineFrame() {
    // No active socket => no filesystem or Steam lookups, even in the real frame path.
    installed=true;
    refreshAt=0;
    steam_frame(true);
    installed=false;
    session.begin(true,true,steam_role(),steam_host());
}
} // namespace
void on_disconnect(uint64_t peer) { session.disconnect(peer); }
void on_packet(uint64_t from, const void* data, int size) {
    ++delivered; deliveredBy = from;
    Wire w;
    if (decode(data,size,w)) session.packet(from,w,testTick,media);
}
int simulate() {
    setup();
    sync();
    CHECK(steam_role() == Role::Offline && !steam_host() && steam_peer_count() == 0);
    listenHook(&token, 0, 0, nullptr);
    feed("net: hosting on Steam as 76561198");
    sync();
    CHECK(steam_role() == Role::Unknown && steam_peer_count() == 0);
    feed("000000001\r\nsteam: creating a lobby\n");
    sync();
    CHECK(steam_role() == Role::Host && steam_host() == local && steam_peer_count() == 0);
    links[1] = {friendId, connected, 7};
    acceptHook(&token, 1);
    feed("net: Steam connection 1 sends at up to 1024 KB/s\nnet: a joiner's mods differ from this game's, sent its 38 mod(s)\n");
    sync();
    CHECK(!accepted && !steam_send(friendId, &token, 4) && steam_peer_count() == 0);
    feed("net: Steam connection 1 closed by the peer, end reason 1000: Application closed connection\nnet: player -1 left\n");
    closeHook(&token, 1, 0, nullptr, false);
    links[4] = {friendId, connected, 7};
    acceptHook(&token, 4);
    feed("net: Steam connection 4 sends at up to 1024 KB/s\nnet: player 1 joined, drives nothing\n");
    sync(false);
    CHECK(steam_role() == Role::Host && steam_peer_count() == 1 && !accepted && !steam_send(friendId, &token, 4));
    sync();
    CHECK(accepted == 1 && steam_peer_count() == 1 && steam_send(friendId, &token, 4) && sent == 1);
    CHECK(!steam_send(leader, &token, 4) && !steam_send(friendId, &token, 65));
    links[2] = {leader, connected, 7};
    acceptHook(&token, 2);
    CHECK(!steam_send(friendId, &token, 4)); // revision changed before next frame
    feed("net: Steam connection 2 sends at up to 1024 KB/s\n");
    sync();
    CHECK(steam_peer_count() == 1 && !steam_send(leader, &token, 4)); // still comparing mods
    CHECK(steam_send(friendId, &token, 4)); // existing listeners are not interrupted
    feed("net: player 2 joined, drives nothing\n");
    sync();
    CHECK(roster.count == 2 && steam_peer_count() == 2 && steam_send(leader, &token, 4));
    feed("net: Steam connection 4 closed by the peer, end reason 1000: Application closed connection\nnet: player 1 left\n");
    closeHook(&token, 4, 0, nullptr, false);
    sync();
    CHECK(roster.count == 1 && steam_peer_count() == 1 && !steam_send(friendId, &token, 4));
    stopHook(&token, 7);
    sync();
    CHECK(steam_role() == Role::Offline && steam_peer_count() == 0 && closed >= 2);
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
    CHECK(steam_role() == Role::Guest && steam_host() == leader && roster.count == 1 && steam_peer_count() == 1);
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
    CHECK(steam_role() == Role::Unknown && !steam_host() && steam_peer_count() == 0);
    links[1].state = connected;
    feed("net: back with the host as player 2 after 0.5 s and 1 attempt(s)\n");
    sync();
    CHECK(steam_role() == Role::Guest && steam_peer_count() == 1);
    const auto rev=snapshot().revision;
    canClose=canStop=false;
    CHECK(!closeHook(&token,1,0,nullptr,false) && !stopHook(&token,7));
    CHECK(snapshot().revision==rev && steam_send(leader,&token,4));
    canClose=canStop=true;
    links[6]={friendId,connected,7};
    acceptHook(&token,6);
    CHECK(stopHook(&token,7));
    sync();
    CHECK(!snapshot().listener && snapshot().count==2); // Only outgoing connections survive.
    CHECK(steam_role()==Role::Guest && steam_host()==leader && steam_send(leader,&token,4));
    session.begin(true,false,steam_role(),steam_host());
    CHECK(session.project(true,testTick).role==static_cast<uint32_t>(Role::Guest));
    closeHook(&token,1,0,nullptr,false);
    sync();
    CHECK(!steam_host() && !steam_send(friendId,&token,4));
    closeHook(&token,3,0,nullptr,false);
    CHECK(!snapshot().count && !snapshot().listener);
    offlineFrame();
    CHECK(steam_role()==Role::Offline && !steam_host() && session.role==Role::Unknown);
    CHECK(journal.state.role==Role::Unknown && journal.state.host==leader);
    // Neither a live connection alone nor the wrong peer plus a recovery event is sufficient.
    outHandle=4; links[4]={friendId,connected,0};
    connectHook(&token,nullptr,0,0,nullptr);sync();
    CHECK(steam_role()==Role::Unknown);
    feed("net: back with the host as player 2 after 0.5 s and 1 attempt(s)\n");sync();
    CHECK(steam_role()==Role::Unknown && !steam_send(friendId,&token,4));
    outHandle=5;links[5]={leader,connected,0};
    connectHook(&token,nullptr,0,0,nullptr);sync();
    CHECK(steam_role()==Role::Guest && steam_host()==leader);
    session.begin(true,true,steam_role(),steam_host());
    CHECK(!session.project(true,testTick).track && lastSent.echo==testTick && lastSent.flags==Inside);
    Wire reply{};reply.echo=testTick;reply.track=456;reply.album=987;reply.pos=500;reply.len=5000;reply.flags=Enabled|Playing;
    enqueue(leader,reply);testTick+=40;session.begin(true,true,steam_role(),steam_host());
    auto lane=session.project(true,testTick);
    CHECK(lane.track==456 && lane.album==987 && lane.position==520);
    testTick+=500;session.project(true,testTick);reply.echo=lastSent.echo;
    // Replace the same host's handle between frames. No socket-free tick or new ID.
    closeHook(&token,5,0,nullptr,false);outHandle=1;
    connectHook(&token,nullptr,0,0,nullptr);sync();
    CHECK(steam_role()==Role::Guest && steam_host()==leader && !session.receiver.host);
    const int beforeReplacement=sent;
    session.begin(true,true,steam_role(),steam_host());
    lane=session.project(true,testTick); // Same timer quantum as the retired request.
    CHECK(sent==beforeReplacement && !lane.track && !lane.album);
    enqueue(leader,reply);testTick+=10;session.begin(true,true,steam_role(),steam_host());
    lane=session.project(true,testTick);
    CHECK(sent==beforeReplacement+1 && lastSent.echo==testTick);
    CHECK(!lane.track && !lane.album && !lane.position && !(lane.flags&Playing));
    closeHook(&token,1,0,nullptr,false);closeHook(&token,4,0,nullptr,false);
    CHECK(!snapshot().count && !snapshot().listener);
    offlineFrame();offlineFrame();
    CHECK(journal.state.host==leader && session.role==Role::Unknown);
    feed("net: left the session, 0.00 s to send what was queued\nnet: back with the host as player 2 after 5 s and 2 attempt(s)\n");
    CHECK(!journal.state.host && journal.state.role==Role::Unknown);
    session.begin(false,false,Role::Offline,0);
    session.begin(true,false,Role::Offline,0);CHECK(session.role==Role::Offline);

    // Membership refresh must not deliver a queued request into the old station.
    listenHook(&token,0,0,nullptr);links[6]={friendId,connected,7};acceptHook(&token,6);
    feed("net: hosting on Steam as 76561198000000001\nnet: Steam connection 6 sends at up to 1024 KB/s\nnet: player 1 joined, drives nothing\n");
    sync();CHECK(steam_role()==Role::Host);
    media.magic=Magic;media.role=static_cast<uint32_t>(Role::Host);media.flags=Enabled|Playing;
    media.track=777;media.album=888;media.stamp=testTick;media.duration=10000;
    Wire ping{};ping.flags=Inside;ping.echo=800000;enqueue(friendId,ping);
    installed=true;refreshAt=UINT64_MAX;wasEnabled=true; // Already refreshed by sync(), no journal I/O.
    steam_frame(true);installed=false;
    CHECK(queued==1 && session.role==Role::Offline);
    session.begin(true,true,steam_role(),steam_host());
    lane=session.project(false,testTick);
    CHECK(queued==0 && (lane.flags&Audience) && !(lane.flags&Inside));
    CHECK(lastSent.echo==ping.echo && lastSent.track==777 && lastSent.album==888);
    closeHook(&token,6,0,nullptr,false);sync();
    CHECK(!(session.project(false,testTick+1).flags&Audience));
    stopHook(&token,7);sync();
    CHECK(steam_role()==Role::Offline && !steam_host());

    // Host-side reconnect: friend drops (end reason), reconnects on a new handle,
    // and is re-admitted once "player N's reconnect agreed on ..." is logged.
    static_assert(reliable == (8 | 32));
    listenHook(&token, 0, 0, nullptr);
    links[2] = {friendId, connected, 7};
    acceptHook(&token, 2);
    feed("net: hosting on Steam as 76561198000000001\nnet: Steam connection 2 sends at up to 1024 KB/s\nnet: player 1 joined, drives nothing\n");
    sync();
    CHECK(steam_role() == Role::Host && roster.count == 1 && steam_peer_count() == 1 && steam_send(friendId, &token, 4));
    feed("net: Steam connection 2 closed by the peer, end reason 5003: Timed out\n");
    closeHook(&token, 2, 0, nullptr, false);
    sync();
    CHECK(steam_role() == Role::Host && roster.count == 0 && steam_peer_count() == 0 && !steam_send(friendId, &token, 4));
    links[5] = {friendId, connected, 7};
    acceptHook(&token, 5);
    feed("net: Steam connection 5 sends at up to 1024 KB/s\n");
    sync();
    CHECK(steam_role() == Role::Host && roster.count == 0 && steam_peer_count() == 0 && !steam_send(friendId, &token, 4));
    feed("net: player 1's reconnect agreed on 5 of 5 block(s) after 0.42 s\n");
    sync();
    CHECK(steam_role() == Role::Host && roster.count == 1 && steam_peer_count() == 1 && roster.peers[0].handle == 5 && steam_send(friendId, &token, 4));
    testTick += 50;
    media.stamp = testTick;
    Wire reconnPing{};
    reconnPing.flags = Inside;
    reconnPing.echo = 900000;
    enqueue(friendId, reconnPing);
    session.begin(true, true, steam_role(), steam_host());
    lane = session.project(false, testTick);
    CHECK(queued == 0 && (lane.flags & Audience) && !(lane.flags & Inside));
    CHECK(lastSent.echo == reconnPing.echo && lastSent.track == 777 && lastSent.album == 888);
    closeHook(&token, 5, 0, nullptr, false);
    stopHook(&token, 7);
    sync();
    CHECK(steam_role() == Role::Offline && !steam_host() && steam_peer_count() == 0);
    std::puts("Steam lifecycle, roles, reconnects, first ping, v2 transport: PASS");
    return 0;
}
} // namespace radio
int main() { return radio::simulate(); }
