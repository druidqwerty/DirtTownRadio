#pragma once
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstddef>
#include <cstring>

namespace radio {
using Tick = uint64_t;
constexpr uint32_t Magic = 0x31525444; // DTR1, little endian
constexpr uint32_t Enabled=1, Playing=2, Inside=4, Audience=8;
constexpr uint32_t MaxLength=24*3600*1000;
inline bool fresh(Tick now, Tick then, Tick ttl) { return then && then <= now && now-then <= ttl; }

// One writer per 64-byte lane: game at offset 0, local player at offset 64.
struct alignas(64) Lane {
    int32_t seq{};
    uint32_t magic{};
    Tick stamp{};
    uint64_t track{};
    uint32_t position{},duration{},flags{},role{},rtt{},reserved[5]{};
};
static_assert(sizeof(Lane)==64 && offsetof(Lane,rtt)==40);
struct Wire {
    uint32_t magic=Magic, flags=0;
    Tick echo=0;
    uint64_t track=0;
    uint32_t pos=0,len=0;
};
static_assert(sizeof(Wire)==32);
inline uint32_t advance(uint32_t pos,uint32_t duration, Tick elapsed) {
    return static_cast<uint32_t>(std::min<Tick>(duration, pos+elapsed));
}
inline bool validSong(uint64_t id,uint32_t pos,uint32_t len) {
    return id && len>=1000 && len<=MaxLength && pos<len;
}
inline bool decode(const void* bytes,int size,Wire& w) {
    if (!bytes || size!=sizeof(w)) return false;
    std::memcpy(&w,bytes,sizeof(w));
    return w.magic==Magic && w.echo!=0;
}
struct Station {
    struct Listener { uint64_t id=0; Tick seen=0,echo=0; bool seat=false; };
    std::array<Listener,4> users{};
    bool audible(Tick now) const {
        for (auto& u:users) if (u.seat && fresh(now,u.seen,1800)) return true;
        return false;
    }
    bool answer(uint64_t user,const Wire& ping,Tick now,const Lane& media,Wire& out) {
        if (!user || (ping.flags & ~Inside) || ping.track || ping.len || ping.pos) return false;
        Listener* slot=nullptr;
        for(auto& u:users) {
            if (u.id==user) { slot=&u;break; }
            if (!fresh(now,u.seen,1800)) slot=&u;
        }
        if (!slot || (slot->id==user && fresh(now,slot->seen,1800) && ping.echo<=slot->echo)) return false;
        *slot={user,now,ping.echo,(ping.flags & Inside)!=0};
        out=Wire{}; out.echo=ping.echo; out.flags=Enabled;
        if (slot->seat && fresh(now,media.stamp,850) && (media.flags & Enabled) &&
            validSong(media.track,media.position,media.duration)) {
            const bool live=(media.flags & Playing)!=0;
            const auto pos=advance(media.position,media.duration,live ? now-media.stamp : 0);
            if(pos<media.duration) {
                out.track=media.track; out.len=media.duration; out.pos=pos;
                if(live) out.flags|=Playing;
            }
        }
        return true;
    }
};
struct Receiver {
    uint64_t host=0;
    Tick last=0,accepted=0,arrival=0;
    std::array<Tick,4> pending{};
    Wire state{};
    uint32_t rtt=0;
    bool inside=false;
    bool request(uint64_t peer,Tick now,bool seat,Wire& ping) {
        if (host!=peer || inside!=seat) { *this=Receiver{}; host=peer; inside=seat; }
        if (!peer || fresh(now,last,499)) return false;
        last=now; pending[3]=pending[2]; pending[2]=pending[1]; pending[1]=pending[0]; pending[0]=now;
        ping=Wire{}; ping.echo=now; ping.flags=seat?Inside:0;
        return true;
    }
    bool take(uint64_t from,const Wire& w,Tick now) {
        if (!from || from!=host || !inside || w.echo<=accepted || !fresh(now,w.echo,1200) ||
            std::find(pending.begin(),pending.end(),w.echo)==pending.end() ||
            (w.flags & ~Playing)!=Enabled) return false;
        if (w.track ? !validSong(w.track,w.pos,w.len) : (w.pos || w.len || (w.flags&Playing))) return false;
        state=w; arrival=now; accepted=w.echo; rtt=static_cast<uint32_t>(now-w.echo);
        return true;
    }
    void project(Tick now,Lane& lane) const {
        if (!inside || !fresh(now,arrival,1800) || !state.track) return;
        const auto elapsed=(state.flags&Playing)? now-arrival+rtt/2:0;
        const auto pos=advance(state.pos,state.len,elapsed);
        if (pos>=state.len) return;
        lane.rtt=rtt; lane.position=pos; lane.duration=state.len; lane.track=state.track;
        lane.flags|=state.flags;
    }
};
}
