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
    put(w,0x1200,4);CHECK(!seated(base,b));put(g,0x11a84,-1);CHECK(!seated(base,b));
    put(g,0x11a84,1);CHECK(!seated(base,b));put(g,0x11a84,0);put(g,0x11b34,8);CHECK(!seated(base,b));
}
void airTests() {
    Station st; Receiver guest; Wire ping,reply; Lane host{},f{};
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
    Wire w;CHECK(!decode(&w,31,ping));CHECK(!decode(nullptr,32,ping));w.echo=4;CHECK(decode(&w,32,ping));
    w.magic=0;CHECK(!decode(&w,32,ping));w=reply;w.flags=0xffffffff;CHECK(!guest.take(12,w,4100));
    w=reply;w.track=1;w.len=10;CHECK(!guest.take(12,w,4100));
    for(int i=0;i<500;++i) {
        Station station; Receiver client; Wire p,r; Lane out{};
        const uint64_t delay=5+i%165;
        const Tick local=30000+i*754;const Tick remote=900000+i*238;
        host.track=uint64_t(500+i);host.stamp=remote;host.position=5000+i;
        CHECK(client.request(15,local,true,p));CHECK(station.answer(16,p,remote+delay,host,r));
        CHECK(client.take(15,r,local+delay*2));client.project(local+delay*2+50,out);
        CHECK(out.track==host.track && out.position==host.position+delay*2+50);
    }
}
int main(){seatTests();airTests();std::printf("PASS: %d checks incl 500 simulated links, not a live session\n",checks);}
