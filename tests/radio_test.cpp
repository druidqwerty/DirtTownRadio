#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <vector>
#include "../native/seat.hpp"
#include "../native/sync.hpp"
using namespace radio;
int checks=0;
#define CHECK(c) do { if(!(c)) { std::printf("Failed line %d: %s\n",__LINE__,#c); std::exit(1); } ++checks; } while(false)
template<typename T> void put(Addr p,size_t off,T n){std::memcpy(reinterpret_cast<void*>(p+off),&n,sizeof(n));}
void seatTests() {
    std::vector<char> buf(0x40000), image(0x224f000), av(0x2000), car(0x2000), spec(0x600);
    Addr b=Addr(buf.data()),g=(b+0x1ad8f)&~Addr(31),base=Addr(image.data()),v=base+0x1e8e750;
    Addr w=Addr(av.data()),c=Addr(car.data()),s=Addr(spec.data()),m[]={c,0,w}; int owners[]={1,-1,1};
    put(b,0x7c8,g); put(g,0x11870,Addr(m)); put(g,0x11878,Addr(3)); put(g,0x11b34,1); put(g,0x117a0,Addr(1));
    put(g,0x11b38,Addr(owners)); put(g,0x11b40,Addr(3)); put(g,0x11b48,Addr(3)); put(g,0x11a88,2);
    put(c,0,v);put(v,0x38,base+0x1b7ddb0);put(w,0,base+0x1e90f00);put(w,0x1200,-1);
    if(!driveable(base,c)) std::printf("base=%llx v=%llx delta=%llx c=%llx ptr=%llx f=%llx expected=%llx stowed=%d\n",base,v,v-base,c,ptr(c,0),ptr(v,0x38),base+0x1b7ddb0,byteAt(c,0xa1));
    if(!seated(base,b)) std::printf("G=%d active=%d tool=%d type=%d player=%d owner=%d slots=%llu/%llu array=%d count=%llu first=%llu\n",ptr(b,0x7c8)==g,number(g,0x11a84),number(g,0x11a88),driveable(base,c),number(g,0x11b34),number(ptr(g,0x11b38),0),ptr(g,0x11b40),ptr(g,0x11b48),ptr(ptr(g,0x11870),0)==c,ptr(g,0x11878),ptr(g,0x117a0));
    CHECK(seated(base,b)); owners[0]=2; CHECK(!seated(base,b)); owners[0]=1;
    put(c,0xa1,uint8_t(1));CHECK(!seated(base,b));put(c,0xa1,uint8_t(0));
    for (int off : {0x685,0x688,0x676,0x677,0x694,0x1cd0}) {put(b,off,uint8_t(1));CHECK(!seated(base,b));put(b,off,uint8_t(0));}
    put(g,0x11a88,1);CHECK(!seated(base,b));put(g,0x11a88,2);
    put(g,0x11a84,2);CHECK(!seated(base,b)); owners[0]=2;
    put(w,0x1200,0);put(w,0x1204,2);put(c,0x1d70,s);put(v,0x38,base+0x1b665e0);put(s,0x500,uint8_t(1));put(s,0x518,3);
    CHECK(seated(base,b));put(s,0x518,2);CHECK(!seated(base,b));put(s,0x518,33);CHECK(!seated(base,b));
    put(s,0x518,3);put(s,0x500,uint8_t(0));CHECK(!seated(base,b));put(s,0x500,uint8_t(1));
    // The other two passenger layouts have their own seat counts. The owner is
    // still a different driver, and no passenger slot may extend past the spec.
    put(c,0x10a8,s);v=base+0x1e90280;put(c,0,v);put(v,0x38,base+0x1b7ddb0);
    put(s,0x3f0,3);CHECK(seated(base,b));put(s,0x3f0,2);CHECK(!seated(base,b));
    v=base+0x1e91a20;put(c,0,v);put(v,0x38,base+0x1b7ddb0);
    put(s,0x460,2);put(s,0x448,1);CHECK(seated(base,b));put(s,0x448,0);CHECK(!seated(base,b));
    put(s,0x460,UINT32_MAX);put(s,0x448,4);CHECK(!seated(base,b));put(s,0x460,2);
    put(w,0x1204,-1);CHECK(!seated(base,b));put(w,0x1204,2);
    put(w,0x1200,4);CHECK(!seated(base,b));put(g,0x11a84,-1);CHECK(!seated(base,b));
    put(g,0x11a84,1);CHECK(!seated(base,b));put(g,0x11a84,0);put(g,0x11b34,8);CHECK(!seated(base,b));
}
void airTests() {
    Station st; Receiver guest; Wire ping,reply; Lane host{},f{};
    host.magic=Magic;host.role=static_cast<uint32_t>(Role::Host);host.album=1234;
    host.track=42;host.stamp=600000;host.duration=240000;host.position=73000;host.flags=Enabled|Playing;
    CHECK(guest.request(11,3000,true,ping)); CHECK(!guest.request(11,3200,true,ping));
    CHECK(st.answer(20,ping,600060,host,reply)); CHECK(st.audible(600061));CHECK(!st.audible(601861));
    CHECK(!guest.take(12,reply,3120)); CHECK(guest.take(11,reply,3120));CHECK(!guest.take(11,reply,3150));
    guest.project(3200,f);CHECK(f.track==42 && f.position==73200 && f.rtt==120);
    f={};guest.project(5000,f);CHECK(!f.track);CHECK(!st.answer(20,ping,600065,host,reply));
    CHECK(guest.request(11,3500,false,ping));CHECK(st.answer(20,ping,600560,host,reply));
    CHECK(!reply.track && !st.audible(600561));CHECK(!guest.take(11,reply,3610));
    CHECK(guest.request(11,3650,true,ping));CHECK(st.answer(20,ping,600710,host,reply));CHECK(guest.take(11,reply,3770));
    guest.project(3800,f);CHECK(f.position==73800);CHECK(guest.request(12,4000,true,ping));
    f={}; guest.project(4000,f);CHECK(f.track==0);CHECK(!guest.take(11,reply,4001));
    CHECK(st.answer(20,ping,601000,host,reply));CHECK(!reply.track);CHECK(!guest.take(12,reply,5201));
    Wire w;w.echo=4;CHECK(!decode(&w,32,ping));CHECK(!decode(nullptr,sizeof(w),ping));CHECK(decode(&w,sizeof(w),ping));
    w.magic=0x31525444;CHECK(!decode(&w,sizeof(w),ping));w=reply;w.flags=0xffffffff;CHECK(!guest.take(12,w,4100));
    w=reply;w.track=1;w.len=10;CHECK(!guest.take(12,w,4100));
    for(int i=0;i<500;++i) {
        Station station; Receiver client; Wire p,r; Lane out{};
        const uint64_t delay=5+i%165;
        const Tick local=30000+i*754;const Tick remote=900000+i*238;
        host.track=uint64_t(500+i);host.stamp=remote;host.position=5000+i;
        CHECK(client.request(15,local,true,p));CHECK(station.answer(16,p,remote+delay,host,r));
        CHECK(client.take(15,r,local+delay*2));client.project(local+delay*2+50,out);
        CHECK(out.track==host.track && out.album==host.album && out.position==host.position+delay*2+50);
    }
}
void mediaTests() {
    CHECK(AdapterVersion==0x00030000u && Magic==0x32525444 && sizeof(Wire)==40 && sizeof(Lane)==64 &&
          offsetof(Lane,reserved)==44 && offsetof(Lane,album)==48 && offsetof(Lane,tail)==56);
    Lane song{};song.magic=Magic;song.role=static_cast<uint32_t>(Role::Host);song.stamp=100000;
    song.track=MaxMediaId;song.album=MaxMediaId;song.duration=10000;song.position=1000;song.flags=Enabled|Playing;
    Station station;Receiver guest;Wire p,r,decoded;Lane lane{};lane.flags=Inside;
    CHECK(guest.request(1,2000,true,p));CHECK(station.answer(2,p,100010,song,r));
    CHECK(decode(&r,sizeof(r),decoded) && decoded.track==MaxMediaId && decoded.album==MaxMediaId);
    Wire bad=r;bad.track=MaxMediaId+1;CHECK(!decode(&bad,sizeof(bad),decoded) && !guest.take(1,bad,2010));
    bad=r;bad.album=MaxMediaId+1;CHECK(!decode(&bad,sizeof(bad),decoded) && !guest.take(1,bad,2010));
    bad=r;bad.track=0;bad.pos=bad.len=0;bad.flags=Enabled;CHECK(!decode(&bad,sizeof(bad),decoded) && !guest.take(1,bad,2010));
    bad=p;bad.album=5;CHECK(!station.answer(3,bad,100011,song,decoded));
    CHECK(guest.take(1,r,2020));guest.project(2030,lane);
    CHECK(lane.track==MaxMediaId && lane.album==MaxMediaId && lane.position==1030);
    guest.project(3821,lane); // Reuse the output to expose a stale ID or flags.
    CHECK(!lane.track && !lane.album && !lane.position && !lane.duration && !lane.rtt && lane.flags==Inside);
    CHECK(!guest.state.track && !guest.state.album);
    CHECK(guest.request(1,4000,true,p));song.track=1;song.album=0;
    CHECK(station.answer(2,p,100850,song,r) && r.track==1 && !r.album);
    CHECK(guest.take(1,r,4010));guest.project(4011,lane);CHECK(lane.track==1 && !lane.album);
    CHECK(guest.request(1,4500,true,p));CHECK(station.answer(2,p,100851,song,r) && !r.track && !r.album);
    CHECK(guest.take(1,r,4510));guest.project(4511,lane);CHECK(!lane.track && !lane.album && lane.flags==Inside);
    song.stamp=102000;song.album=456;song.position=9990;
    CHECK(guest.request(1,5000,true,p));CHECK(station.answer(2,p,102000,song,r) && r.album==456);
    CHECK(guest.take(1,r,5008));guest.project(5008,lane);CHECK(lane.position==9994 && lane.track==1 && lane.album==456);
    guest.project(5014,lane);CHECK(!lane.track && !lane.album && lane.flags==Inside);
    ++p.echo;CHECK(station.answer(2,p,102010,song,r) && !r.track && !r.album);
    song.position=0;song.album=MaxMediaId+1;++p.echo;CHECK(station.answer(2,p,102011,song,r) && !r.track && !r.album);
    song.album=3;song.track=MaxMediaId+1;++p.echo;CHECK(station.answer(2,p,102012,song,r) && !r.track && !r.album);
    song.track=0;++p.echo;CHECK(station.answer(2,p,102013,song,r) && !r.track && !r.album);
    song.track=55;song.role=static_cast<uint32_t>(Role::Guest);++p.echo;
    CHECK(station.answer(2,p,102014,song,r) && !r.track && !r.album); // Old client snapshot at promotion.
    song.role=static_cast<uint32_t>(Role::Host);song.magic=0x31525444;++p.echo;
    CHECK(station.answer(2,p,102015,song,r) && !r.track && !r.album);
    station.forget(2);CHECK(!station.audible(102016));
    song.magic=Magic;
    for (unsigned i=1;i<8;++i) {
        p.flags=(i==7 ? Inside : 0); // Standing guests must not crowd out the last seated slot.
        CHECK(station.answer(i,p,102020,song,r) && (i==7 ? r.track==55 && r.album==3 : !r.track && !r.album));
    }
    CHECK(station.audible(102020));station.forget(7);CHECK(!station.audible(102020));
}
void asymmetricTests() {
    for (unsigned outbound : {10u,500u}) for (bool playing : {true,false}) {
        const unsigned inbound=510-outbound;
        Lane media{},lane{};media.magic=Magic;media.role=static_cast<uint32_t>(Role::Host);
        media.stamp=8000000;media.track=25;media.album=66;media.flags=Enabled|(playing?Playing:0);
        media.position=2500;media.duration=60000;
        Station station;Receiver guest;Wire p,r;
        CHECK(guest.request(1,1000,true,p));CHECK(station.answer(2,p,media.stamp+outbound,media,r));
        CHECK(guest.take(1,r,1000+outbound+inbound));guest.project(1540,lane);
        CHECK(lane.track==25 && lane.album==66 && lane.rtt==510);
        CHECK(lane.position==(playing ? 2500+outbound+255+30 : 2500));
        // With no shared clock, the unavoidable signed estimate error is +/-245 ms.
        CHECK(int(lane.position)-int(playing?3040:2500)==(playing?int(outbound)-255:0));
        CHECK(guest.request(1,1600,true,p));r.echo=p.echo;guest.invalidate();
        CHECK(!guest.take(1,r,1610));guest.project(1610,lane);CHECK(!lane.track && !lane.album);
        CHECK(!guest.request(1,1611,true,p)); // Broken transport does not cause a busy retry loop.
    }
}
namespace radio {
namespace {
struct BusPacket { uint64_t from{}, to{}; Wire wire{}; };
uint64_t busSender = 0;
std::vector<BusPacket> busQueue;
}
bool steam_send(uint64_t user, const void* data, int bytes) {
    Wire w{};
    if (!data || bytes != static_cast<int>(sizeof(w))) return false;
    std::memcpy(&w, data, sizeof(w));
    busQueue.push_back({busSender, user, w});
    return true;
}
void steam_receive() {}
}
void multiCarTests() {
    constexpr uint64_t hostId = 100, guest1Id = 101, guest2Id = 102;
    Session hostSession{}, guest1Session{}, guest2Session{};
    Lane hostMedia{};
    hostMedia.magic = Magic;
    hostMedia.role = static_cast<uint32_t>(Role::Host);
    hostMedia.track = 9001;
    hostMedia.album = 77;
    hostMedia.duration = 180000;
    hostMedia.position = 30000;
    hostMedia.stamp = 500000;
    hostMedia.flags = Enabled | Playing;

    hostSession.begin(true, true, Role::Host, hostId);
    guest1Session.begin(true, true, Role::Guest, hostId);
    guest2Session.begin(true, true, Role::Guest, hostId);

    auto flushToHost = [&](Tick hostNow) {
        std::vector<BusPacket> pending;
        pending.swap(busQueue);
        busSender = hostId;
        for (const auto& pkt : pending) {
            CHECK(pkt.to == hostId);
            hostSession.packet(pkt.from, pkt.wire, hostNow, hostMedia);
        }
    };
    auto flushToGuests = [&](Tick g1Now, Tick g2Now) {
        std::vector<BusPacket> pending;
        pending.swap(busQueue);
        for (const auto& pkt : pending) {
            CHECK(pkt.from == hostId);
            if (pkt.to == guest1Id) guest1Session.packet(hostId, pkt.wire, g1Now, Lane{});
            else if (pkt.to == guest2Id) guest2Session.packet(hostId, pkt.wire, g2Now, Lane{});
            else CHECK(false);
        }
    };

    // 0. Host in Car A, 0 seated listeners, 2 connected peers.
    Lane hostLane = hostSession.project(true, 500000, 2);
    CHECK(hostLane.tail[0] == AdapterVersion);
    CHECK(hostSession.station.seatedCount(500000) == 0u);
    CHECK((hostLane.reserved & 0xFFu) == 0u && ((hostLane.reserved >> 8) & 0xFFu) == 2u);
    CHECK((hostLane.flags & Inside) != 0 && (hostLane.flags & Audience) == 0);

    // 1. Host in Car A, Guest 1 in Car B, Guest 2 in Car C -> same track/album and synced position.
    busQueue.clear();
    busSender = guest1Id;
    (void)guest1Session.project(true, 10000, 1);
    busSender = guest2Id;
    (void)guest2Session.project(true, 25000, 1);
    CHECK(busQueue.size() == 2);
    flushToHost(500040);
    CHECK(busQueue.size() == 2);
    hostLane = hostSession.project(true, 500040, 2);
    CHECK(hostLane.tail[0] == AdapterVersion);
    CHECK(hostSession.station.seatedCount(500040) == 2u);
    CHECK((hostLane.reserved & 0xFFu) == 2u && ((hostLane.reserved >> 8) & 0xFFu) == 2u);
    CHECK((hostLane.flags & Inside) != 0 && (hostLane.flags & Audience) != 0);
    // Peer count clamps to 64.
    Lane clampedHostLane = hostSession.project(true, 500040, 99);
    CHECK((clampedHostLane.reserved & 0xFFu) == 2u && ((clampedHostLane.reserved >> 8) & 0xFFu) == 64u);
    flushToGuests(10080, 25080);
    busSender = guest1Id;
    Lane g1 = guest1Session.project(true, 10100, 1);
    busSender = guest2Id;
    Lane g2 = guest2Session.project(true, 25100, 1);
    CHECK(g1.tail[0] == AdapterVersion && (g1.reserved & 0xFFu) == 0u && ((g1.reserved >> 8) & 0xFFu) == 1u);
    CHECK(g2.tail[0] == AdapterVersion && (g2.reserved & 0xFFu) == 0u && ((g2.reserved >> 8) & 0xFFu) == 1u);
    CHECK(g1.track == 9001 && g1.album == 77 && g1.position == 30100 && (g1.flags & (Inside | Enabled | Playing)) == (Inside | Enabled | Playing));
    CHECK(g2.track == 9001 && g2.album == 77 && g2.position == 30100 && g2.position == g1.position && (g2.flags & (Inside | Enabled | Playing)) == (Inside | Enabled | Playing));

    // 2. Host exits Car A on foot -> Audience stays active, seatedCount=2, and both guests keep listening.
    hostMedia.stamp = 500600;
    hostMedia.position = 30600;
    busQueue.clear();
    busSender = guest1Id;
    (void)guest1Session.project(true, 10600, 1);
    busSender = guest2Id;
    (void)guest2Session.project(true, 25600, 1);
    CHECK(busQueue.size() == 2);
    flushToHost(500640);
    CHECK(busQueue.size() == 2);
    hostLane = hostSession.project(false, 500640, 2);
    CHECK(hostLane.tail[0] == AdapterVersion);
    CHECK(hostSession.station.seatedCount(500640) == 2u);
    CHECK((hostLane.reserved & 0xFFu) == 2u && ((hostLane.reserved >> 8) & 0xFFu) == 2u);
    CHECK((hostLane.flags & Inside) == 0 && (hostLane.flags & Audience) != 0);
    flushToGuests(10680, 25680);
    busSender = guest1Id;
    g1 = guest1Session.project(true, 10700, 1);
    busSender = guest2Id;
    g2 = guest2Session.project(true, 25700, 1);
    CHECK(g1.track == 9001 && g1.album == 77 && g1.position == 30700 && (g1.flags & Playing) != 0);
    CHECK(g2.track == 9001 && g2.album == 77 && g2.position == 30700 && (g2.flags & Playing) != 0);

    // 3. Guest 1 exits Car B -> Guest 1 goes silent, Guest 2 in Car C keeps listening, seatedCount=1, Audience stays active.
    hostMedia.stamp = 501200;
    hostMedia.position = 31200;
    busQueue.clear();
    busSender = guest1Id;
    g1 = guest1Session.project(false, 11200, 1);
    CHECK(g1.track == 0 && g1.album == 0 && (g1.flags & (Inside | Enabled | Playing)) == 0);
    busSender = guest2Id;
    (void)guest2Session.project(true, 26200, 1);
    CHECK(busQueue.size() == 2);
    flushToHost(501240);
    CHECK(busQueue.size() == 2);
    hostLane = hostSession.project(false, 501240, 2);
    CHECK(hostSession.station.seatedCount(501240) == 1u);
    CHECK((hostLane.reserved & 0xFFu) == 1u && ((hostLane.reserved >> 8) & 0xFFu) == 2u);
    CHECK((hostLane.flags & Inside) == 0 && (hostLane.flags & Audience) != 0);
    // Check 1800ms TTL expiry on seatedCount.
    CHECK(hostSession.station.seatedCount(501240 + 1800) == 1u);
    CHECK(hostSession.station.seatedCount(501240 + 1801) == 0u);
    flushToGuests(11280, 26280);
    busSender = guest1Id;
    g1 = guest1Session.project(false, 11300, 1);
    busSender = guest2Id;
    g2 = guest2Session.project(true, 26300, 1);
    CHECK(g1.track == 0 && g1.album == 0 && (g1.flags & (Inside | Enabled | Playing)) == 0);
    CHECK(g2.track == 9001 && g2.album == 77 && g2.position == 31300 && (g2.flags & (Inside | Enabled | Playing)) == (Inside | Enabled | Playing));

    // 4. Guest 2 exits Car C as well -> seatedCount=0, Audience clears and Guest 2 goes silent.
    busQueue.clear();
    busSender = guest2Id;
    g2 = guest2Session.project(false, 26800, 1);
    CHECK(g2.track == 0 && (g2.flags & (Inside | Enabled | Playing)) == 0);
    flushToHost(501840);
    hostLane = hostSession.project(false, 501840, 2);
    CHECK(hostSession.station.seatedCount(501840) == 0u);
    CHECK((hostLane.reserved & 0xFFu) == 0u && ((hostLane.reserved >> 8) & 0xFFu) == 2u);
    CHECK((hostLane.flags & Inside) == 0 && (hostLane.flags & Audience) == 0);
    // Default argument connectedPeers=0 remains compatible.
    Lane defaultPeersLane = hostSession.project(false, 501840);
    CHECK(defaultPeersLane.tail[0] == AdapterVersion && defaultPeersLane.reserved == 0u);
}
int main(){seatTests();airTests();mediaTests();asymmetricTests();multiCarTests();std::printf("PASS: %d checks incl 500 simulated links, not a live session\n",checks);}
