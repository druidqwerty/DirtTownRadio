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
    std::vector<char> buf(0x40000), image(0x20b0000), av(0x2000), car(0x2000), spec(0x600);
    Addr b=Addr(buf.data()),g=(b+0x1b7af)&~Addr(31),base=Addr(image.data()),v=base+0x1d1cb60;
    Addr w=Addr(av.data()),c=Addr(car.data()),s=Addr(spec.data()),m[]={c,0,w}; int owners[]={1,-1,1};
    put(b,0x1890,g); put(g,0x11820,Addr(m)); put(g,0x11828,Addr(3)); put(g,0x11b14,1); put(g,0x11750,Addr(1));
    put(g,0x11b18,Addr(owners)); put(g,0x11b20,Addr(3)); put(g,0x11b28,Addr(3)); put(g,0x11a50,2);
    put(c,0,v);put(v,0x38,base+0x1a38590);put(w,0,base+0x1d1f2d0);put(w,0x1204,-1);
    if(!driveable(base,c)) std::printf("base=%llx v=%llx delta=%llx c=%llx ptr=%llx f=%llx expected=%llx stowed=%d\n",base,v,v-base,c,ptr(c,0),ptr(v,0x38),base+0x1a38590,byteAt(c,0xa1));
    if(!seated(base,b)) std::printf("G=%d active=%d tool=%d type=%d player=%d owner=%d slots=%llu/%llu array=%d count=%llu first=%llu\n",ptr(b,0x1890)==g,number(g,0x11a4c),number(g,0x11a50),driveable(base,c),number(g,0x11b14),number(ptr(g,0x11b18),0),ptr(g,0x11b20),ptr(g,0x11b28),ptr(ptr(g,0x11820),0)==c,ptr(g,0x11828),ptr(g,0x11750));
    CHECK(seated(base,b)); owners[0]=2; CHECK(!seated(base,b)); owners[0]=1;
    put(c,0xa1,uint8_t(1));CHECK(!seated(base,b));put(c,0xa1,uint8_t(0));
    for (int off : {0xe10,0xe11,0xe1f,0xe22,0xe2e,0x26f0}) {put(b,off,uint8_t(1));CHECK(!seated(base,b));put(b,off,uint8_t(0));}
    put(g,0x11a50,1);CHECK(!seated(base,b));put(g,0x11a50,2);
    put(g,0x11a4c,2);CHECK(!seated(base,b)); owners[0]=2;
    put(w,0x1204,0);put(w,0x1208,2);put(c,0x1d70,s);put(v,0x38,base+0x1a1cfe0);put(s,0x510,uint8_t(1));put(s,0x528,3);
    CHECK(seated(base,b));put(s,0x528,2);CHECK(!seated(base,b));put(s,0x528,33);CHECK(!seated(base,b));
    put(s,0x528,3);put(s,0x510,uint8_t(0));CHECK(!seated(base,b));put(s,0x510,uint8_t(1));
    // The other two passenger layouts have their own seat counts. The owner is
    // still a different driver, and no passenger slot may extend past the spec.
    put(c,0x10a0,s);v=base+0x1d1e650;put(c,0,v);put(v,0x38,base+0x1a38590);
    put(s,0x3f0,3);CHECK(seated(base,b));put(s,0x3f0,2);CHECK(!seated(base,b));
    v=base+0x1d1fe00;put(c,0,v);put(v,0x38,base+0x1a38590);
    put(s,0x460,2);put(s,0x448,1);CHECK(seated(base,b));put(s,0x448,0);CHECK(!seated(base,b));
    put(s,0x460,UINT32_MAX);put(s,0x448,4);CHECK(!seated(base,b));put(s,0x460,2);
    put(w,0x1208,-1);CHECK(!seated(base,b));put(w,0x1208,2);
    put(w,0x1204,4);CHECK(!seated(base,b));put(g,0x11a4c,-1);CHECK(!seated(base,b));
    put(g,0x11a4c,1);CHECK(!seated(base,b));put(g,0x11a4c,0);put(g,0x11b14,8);CHECK(!seated(base,b));
}
void airTests() {
    Station st; Receiver guest; Wire ping,reply; Lane host{},f{};
    host.magic=Magic;host.role=static_cast<uint32_t>(Role::Host);host.album=1234;
    host.track=42;host.stamp=600000;host.duration=240000;host.position=73000;host.flags=Enabled|Playing;
    CHECK(guest.request(11,3000,true,ping)); CHECK(!guest.request(11,3200,true,ping));
    CHECK(st.answer(20,ping,600060,host,reply)); CHECK(st.audible(600061));CHECK(st.audible(604560));CHECK(!st.audible(604561));
    CHECK(!guest.take(12,reply,3120)); CHECK(guest.take(11,reply,3120));CHECK(!guest.take(11,reply,3150));
    guest.project(3200,f);CHECK(f.track==42 && f.position==73200 && f.rtt==120);
    f={};guest.project(8120,f);CHECK(f.track==42 && f.position==78120);
    f={};guest.project(8121,f);CHECK(!f.track);CHECK(!st.answer(20,ping,600065,host,reply));
    CHECK(guest.request(11,3500,false,ping));CHECK(st.answer(20,ping,600560,host,reply));
    CHECK(!reply.track && !st.audible(600561));CHECK(!guest.take(11,reply,3610));
    CHECK(guest.request(11,3650,true,ping));CHECK(st.answer(20,ping,600710,host,reply));CHECK(guest.take(11,reply,3770));
    guest.project(3800,f);CHECK(f.position==73800);CHECK(guest.request(12,4000,true,ping));
    f={}; guest.project(4000,f);CHECK(f.track==0);CHECK(!guest.take(11,reply,4001));
    CHECK(st.answer(20,ping,601000,host,reply));CHECK(!reply.track);CHECK(!guest.take(12,reply,7001));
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
    CHECK(AdapterVersion==0x00040000u && Magic==0x32525444 && sizeof(Wire)==40 && sizeof(Lane)==64 &&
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
    guest.project(7020,lane);
    CHECK(lane.track==MaxMediaId && lane.album==MaxMediaId && lane.position==6020);
    guest.project(7021,lane); // Reuse the output to expose a stale ID or flags.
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
    // Check 4500ms TTL expiry on seatedCount.
    CHECK(hostSession.station.seatedCount(501240 + 4500) == 1u);
    CHECK(hostSession.station.seatedCount(501240 + 4501) == 0u);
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
void jitterAndOutageTests() {
    auto absDiff = [](uint32_t a, uint32_t b) -> uint32_t { return a >= b ? a - b : b - a; };

    // (a) Asymmetric RTT spike (80 ms -> 700 ms -> 80 ms) in both directions shifts projection < 100 ms (not 310 ms).
    for (bool outboundSpike : {true, false}) {
        Station station; Receiver guest; Wire ping, reply; Lane media{}, lane{};
        media.magic = Magic; media.role = static_cast<uint32_t>(Role::Host);
        media.track = 701; media.album = 88; media.duration = 240000; media.flags = Enabled | Playing;
        const Tick hostOrigin = 900000, guestOrigin = 10000;
        const uint32_t basePos = 30000;

        // Clean 80 ms baseline (40 + 40).
        media.stamp = hostOrigin; media.position = basePos;
        CHECK(guest.request(1, guestOrigin, true, ping));
        CHECK(station.answer(2, ping, hostOrigin + 40, media, reply));
        CHECK(guest.take(1, reply, guestOrigin + 80));
        guest.project(guestOrigin + 80, lane);
        CHECK(lane.track == 701 && lane.position == basePos + 80 && lane.rtt == 80);

        // Asymmetric 700 ms spike: either (660 + 40) or (40 + 660). True elapsed from origin at arrival is 1200 ms.
        const Tick up = outboundSpike ? 660 : 40;
        const Tick down = outboundSpike ? 40 : 660;
        media.stamp = hostOrigin + 500 + up;
        media.position = basePos + static_cast<uint32_t>(500 + up);
        CHECK(guest.request(1, guestOrigin + 500, true, ping));
        CHECK(station.answer(2, ping, hostOrigin + 500 + up, media, reply));
        const Tick spikeArrive = guestOrigin + 500 + up + down;
        CHECK(guest.take(1, reply, spikeArrive));
        guest.project(spikeArrive, lane);
        const uint32_t trueAtSpike = basePos + static_cast<uint32_t>(500 + up + down);
        CHECK(lane.track == 701 && lane.rtt == 700);
        CHECK(absDiff(lane.position, trueAtSpike) < 100u);

        // Return to clean 80 ms (40 + 40) -> error shrinks even further.
        media.stamp = hostOrigin + 1300 + 40;
        media.position = basePos + 1340;
        CHECK(guest.request(1, guestOrigin + 1300, true, ping));
        CHECK(station.answer(2, ping, hostOrigin + 1340, media, reply));
        CHECK(guest.take(1, reply, guestOrigin + 1380));
        guest.project(guestOrigin + 1380, lane);
        CHECK(lane.track == 701 && lane.rtt == 80);
        CHECK(absDiff(lane.position, basePos + 1380) < 50u);
    }

    // (b) Temporary 3.5 s packet loss holds playback without reset, > 5.0 s resets; pending[8] and 3000 ms echo TTL work.
    {
        Station station; Receiver guest; Wire ping, reply; Lane media{}, lane{};
        media.magic = Magic; media.role = static_cast<uint32_t>(Role::Host);
        media.track = 702; media.album = 99; media.duration = 240000; media.flags = Enabled | Playing;
        media.stamp = 500000; media.position = 40000;
        CHECK(guest.request(1, 20000, true, ping));
        CHECK(station.answer(2, ping, 500040, media, reply));
        CHECK(guest.take(1, reply, 20080));

        // 3.5 s outage: playback continues seamlessly and station still counts seated listener.
        guest.project(20080 + 3500, lane);
        CHECK(lane.track == 702 && lane.album == 99 && lane.position == 40080 + 3500 && (lane.flags & Playing));
        CHECK(station.seatedCount(500040 + 3500) == 1u);
        CHECK(station.seatedCount(500040 + 4500) == 1u);
        CHECK(station.seatedCount(500040 + 4501) == 0u);

        // Boundary 5.0 s holds, 5.001 s resets cleanly.
        guest.project(20080 + 5000, lane);
        CHECK(lane.track == 702 && lane.position == 40080 + 5000);
        guest.project(20080 + 5001, lane);
        CHECK(lane.track == 0 && lane.album == 0 && (lane.flags & (Enabled | Playing)) == 0);

        // Pending window of 8 pings + 3000 ms echo TTL accepts a 2500 ms delayed reply after 5 newer pings.
        Wire firstPing{}, newerPing{}, delayedReply{};
        media.stamp = 510000; media.position = 50000;
        CHECK(guest.request(1, 30000, true, firstPing));
        CHECK(station.answer(2, firstPing, 510040, media, delayedReply));
        for (Tick dt = 500; dt <= 2500; dt += 500) CHECK(guest.request(1, 30000 + dt, true, newerPing));
        CHECK(guest.take(1, delayedReply, 32500)); // RTT = 2500 ms <= 3000, still in pending[8].
        guest.project(32500, lane);
        CHECK(lane.track == 702 && lane.rtt == 2500 && lane.position == 50040 + 1250);

        // Echo older than 3000 ms is rejected.
        Wire oldPing{}, oldReply{};
        CHECK(guest.request(1, 33000, true, oldPing));
        media.stamp = 513000; media.position = 53000;
        CHECK(station.answer(2, oldPing, 513040, media, oldReply));
        CHECK(!guest.take(1, oldReply, 36001));
    }

    // (c) Explicit host seek (+15 s and -15 s) applies immediately even on high RTT (700 ms).
    {
        Station station; Receiver guest; Wire ping, reply; Lane media{}, lane{};
        media.magic = Magic; media.role = static_cast<uint32_t>(Role::Host);
        media.track = 703; media.album = 12; media.duration = 240000; media.flags = Enabled | Playing;
        media.stamp = 600000; media.position = 30000;
        CHECK(guest.request(1, 40000, true, ping));
        CHECK(station.answer(2, ping, 600040, media, reply));
        CHECK(guest.take(1, reply, 40080));
        CHECK(guest.minRtt == 80);

        // Forward seek +15 s delivered on a 700 ms RTT packet -> instant 100% snap, minRtt stays 80.
        media.stamp = 600850; media.position = 45850;
        CHECK(guest.request(1, 40500, true, ping));
        CHECK(station.answer(2, ping, 600850, media, reply));
        CHECK(guest.take(1, reply, 41200));
        guest.project(41200, lane);
        CHECK(lane.track == 703 && lane.rtt == 700 && lane.position == 45850 + 350);
        CHECK(guest.minRtt == 80);

        // Backward seek -15 s on 700 ms RTT -> instant 100% snap.
        media.stamp = 602050; media.position = 31000;
        CHECK(guest.request(1, 41700, true, ping));
        CHECK(station.answer(2, ping, 602050, media, reply));
        CHECK(guest.take(1, reply, 42400));
        guest.project(42400, lane);
        CHECK(lane.track == 703 && lane.rtt == 700 && lane.position == 31000 + 350);
        CHECK(guest.minRtt == 80);
    }

    // (d) Explicit pause, resume, track change, and stop apply immediately even on high RTT.
    {
        Station station; Receiver guest; Wire ping, reply; Lane media{}, lane{};
        media.magic = Magic; media.role = static_cast<uint32_t>(Role::Host);
        media.track = 704; media.album = 34; media.duration = 180000; media.flags = Enabled | Playing;
        media.stamp = 700000; media.position = 20000;
        CHECK(guest.request(1, 50000, true, ping));
        CHECK(station.answer(2, ping, 700040, media, reply));
        CHECK(guest.take(1, reply, 50080));

        // Pause on 700 ms RTT -> instant snap with no half-RTT added and frozen position.
        media.flags = Enabled; media.stamp = 700850; media.position = 20500;
        CHECK(guest.request(1, 50500, true, ping));
        CHECK(station.answer(2, ping, 700850, media, reply));
        CHECK(guest.take(1, reply, 51200));
        guest.project(51200, lane);
        CHECK(lane.track == 704 && !(lane.flags & Playing) && lane.position == 20500);
        guest.project(51600, lane);
        CHECK(lane.track == 704 && !(lane.flags & Playing) && lane.position == 20500);

        // Resume -> instant snap with half-RTT compensation.
        media.flags = Enabled | Playing; media.stamp = 701800; media.position = 20500;
        CHECK(guest.request(1, 51700, true, ping));
        CHECK(station.answer(2, ping, 701800, media, reply));
        CHECK(guest.take(1, reply, 51900));
        guest.project(51900, lane);
        CHECK(lane.track == 704 && (lane.flags & Playing) && lane.position == 20600);

        // Track change on 700 ms RTT -> instant snap.
        media.track = 705; media.album = 35; media.stamp = 702500; media.position = 5000;
        CHECK(guest.request(1, 52200, true, ping));
        CHECK(station.answer(2, ping, 702500, media, reply));
        CHECK(guest.take(1, reply, 52900));
        guest.project(52900, lane);
        CHECK(lane.track == 705 && lane.album == 35 && lane.position == 5350);

        // Explicit stop (track == 0) -> immediate silence.
        media.track = 0; media.album = 0; media.position = 0; media.flags = Enabled; media.stamp = 703500;
        CHECK(guest.request(1, 53400, true, ping));
        CHECK(station.answer(2, ping, 703500, media, reply));
        CHECK(guest.take(1, reply, 53500));
        guest.project(53500, lane);
        CHECK(lane.track == 0 && lane.album == 0 && (lane.flags & (Enabled | Playing)) == 0);
    }

    // (e) No double rtt/2 on first packet (now == arrival -> pos == w.pos + rtt/2) + edge cases.
    {
        Receiver guest; Wire ping, reply{}; Lane lane{};
        CHECK(guest.request(1, 60000, true, ping));
        reply.echo = ping.echo; reply.flags = Enabled | Playing;
        reply.track = 706; reply.album = 11; reply.pos = 40000; reply.len = 180000;
        CHECK(guest.take(1, reply, 60200)); // rtt = 200
        guest.project(60200, lane);
        CHECK(lane.track == 706 && lane.rtt == 200 && lane.position == 40100); // exact w.pos + rtt/2
        guest.project(60275, lane);
        CHECK(lane.position == 40175); // exact w.pos + rtt/2 + 75

        // estPos >= w.len ends track cleanly while acknowledging echo.
        CHECK(guest.request(1, 60800, true, ping));
        reply.echo = ping.echo; reply.pos = 9950; reply.len = 10000; reply.track = 707; reply.album = 0;
        CHECK(guest.take(1, reply, 60920)); // rtt = 120 -> estPos = 10000 >= w.len
        guest.project(60920, lane);
        CHECK(lane.track == 0 && !guest.state.track);

        // w.len shrinking below prevPos snaps cleanly without exceeding w.len.
        CHECK(guest.request(1, 61400, true, ping));
        reply.echo = ping.echo; reply.track = 708; reply.album = 2; reply.pos = 50000; reply.len = 60000;
        CHECK(guest.take(1, reply, 61480)); // state.pos = 50040
        CHECK(guest.request(1, 61900, true, ping));
        reply.echo = ping.echo; reply.pos = 49000; reply.len = 50000; // prevPos = 50540 >= new w.len
        CHECK(guest.take(1, reply, 61980));
        guest.project(61980, lane);
        CHECK(lane.track == 708 && lane.duration == 50000 && lane.position == 49040);

        // A same-song jitter correction must not resurrect an expired programme.
        CHECK(guest.request(1, 62400, true, ping));
        reply.echo = ping.echo; reply.pos = 49990;
        CHECK(guest.take(1, reply, 62480)); // prevPos 49540, compensated position 50000
        guest.project(62480, lane);
        CHECK(!lane.track && !guest.state.track && guest.accepted == ping.echo);
        CHECK(!guest.take(1, reply, 62481));

        // advance() overflow guard.
        CHECK(advance(1000, 10000, UINT64_MAX) == 10000);
    }
}
int main(){seatTests();airTests();mediaTests();asymmetricTests();multiCarTests();jitterAndOutageTests();std::printf("PASS: %d checks incl 500 simulated links, not a live session\n",checks);}
