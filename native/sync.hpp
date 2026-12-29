#pragma once
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstddef>
#include <cstring>
#include "steam.hpp"

namespace radio {
using Tick = uint64_t;
constexpr uint32_t Magic = 0x32525444; // DTR2, little endian
constexpr uint32_t AdapterVersion = 0x00050000u; // v0.5.0, same v2 wire and lane layout
constexpr uint64_t MaxMediaId = 999999999999ULL;
constexpr uint32_t Enabled=1, Playing=2, Inside=4, Audience=8;
constexpr uint32_t MaxLength=24*3600*1000;
inline bool fresh(Tick now, Tick then, Tick ttl) { return then && then <= now && now-then <= ttl; }

// One writer per 64-byte lane: game at offset 0, local player at offset 64.
struct alignas(64) Lane {
    int32_t seq{};
    uint32_t magic{};
    Tick stamp{};
    uint64_t track{};
    uint32_t position{},duration{},flags{},role{},rtt{},reserved{};
    uint64_t album{}; // 0 if unknown, never present without a track.
    uint32_t tail[2]{};
};
static_assert(sizeof(Lane)==64 && offsetof(Lane,stamp)==8 && offsetof(Lane,track)==16 &&
              offsetof(Lane,position)==24 && offsetof(Lane,duration)==28 && offsetof(Lane,flags)==32 &&
              offsetof(Lane,role)==36 && offsetof(Lane,rtt)==40 && offsetof(Lane,reserved)==44 &&
              offsetof(Lane,album)==48 && offsetof(Lane,tail)==56);
struct Wire {
    uint32_t magic=Magic, flags=0;
    Tick echo=0;
    uint64_t track=0;
    uint32_t pos=0,len=0;
    uint64_t album=0;
};
static_assert(sizeof(Wire)==40 && offsetof(Wire,track)==16 && offsetof(Wire,album)==32);
inline uint32_t advance(uint32_t pos,uint32_t duration, Tick elapsed) {
    if (pos>=duration || elapsed>=duration-pos) return duration;
    return static_cast<uint32_t>(pos+elapsed);
}
inline bool validSong(uint64_t id,uint64_t album,uint32_t pos,uint32_t len) {
    return id && id<=MaxMediaId && album<=MaxMediaId && len>=1000 && len<=MaxLength && pos<len;
}
inline bool decode(const void* bytes,int size,Wire& w) {
    if (!bytes || size!=sizeof(w)) return false;
    std::memcpy(&w,bytes,sizeof(w));
    return w.magic==Magic && w.echo!=0 && w.track<=MaxMediaId && w.album<=MaxMediaId && (w.track || !w.album);
}
struct Station {
    static constexpr Tick ListenerTtl = 4500;
    struct Listener { uint64_t id=0; Tick seen=0,echo=0; bool seat=false; };
    std::array<Listener,8> users{}; // Match the local player-slot bound in seated().
    void forget(uint64_t id) {
        for (auto& u:users) if (u.id==id) u={};
    }
    uint32_t seatedCount(Tick now) const {
        uint32_t n = 0;
        for (const auto& u : users) if (u.seat && fresh(now, u.seen, ListenerTtl)) ++n;
        return n;
    }
    bool audible(Tick now) const {
        return seatedCount(now) > 0;
    }
    bool answer(uint64_t user,const Wire& ping,Tick now,const Lane& media,Wire& out) {
        if (!user || ping.magic!=Magic || !ping.echo || (ping.flags & ~Inside) ||
            ping.track || ping.album || ping.len || ping.pos) return false;
        Listener* slot=nullptr;
        for(auto& u:users) {
            if (u.id==user) { slot=&u;break; }
            if (!fresh(now,u.seen,ListenerTtl)) slot=&u;
        }
        if (!slot || (slot->id==user && fresh(now,slot->seen,ListenerTtl) && ping.echo<=slot->echo)) return false;
        *slot={user,now,ping.echo,(ping.flags & Inside)!=0};
        out=Wire{}; out.echo=ping.echo; out.flags=Enabled;
        if (slot->seat && media.magic==Magic && media.role==static_cast<uint32_t>(Role::Host) &&
            fresh(now,media.stamp,850) && (media.flags & Enabled) &&
            validSong(media.track,media.album,media.position,media.duration)) {
            const bool live=(media.flags & Playing)!=0;
            const auto pos=advance(media.position,media.duration,live ? now-media.stamp : 0);
            if(pos<media.duration) {
                out.track=media.track; out.album=media.album; out.len=media.duration; out.pos=pos;
                if(live) out.flags|=Playing;
            }
        }
        return true;
    }
};
struct Receiver {
    static constexpr Tick EchoTtl = 3000;
    static constexpr Tick HoldTtl = 5000;
    static constexpr uint32_t SeekSnapMs = 2500;
    static constexpr uint32_t CleanJitterMs = 80;
    static constexpr uint32_t MildJitterMs = 200;

    uint64_t host=0;
    Tick last=0,accepted=0,arrival=0;
    std::array<Tick,8> pending{};
    Wire state{};
    uint32_t rtt=0,minRtt=0;
    bool inside=false, first=true, hasClock=false;
    void reset() {
        // GetTickCount64 can repeat across frames. Never reuse an echo after
        // a seat or connection change, even if the Steam ID is unchanged.
        const Tick previous=last;
        *this=Receiver{};
        last=previous;
    }
    bool request(uint64_t peer,Tick now,bool seat,Wire& ping) {
        if (host!=peer || inside!=seat) { reset(); host=peer; inside=seat; }
        if (!peer || now<=last || (!first && fresh(now,last,499))) return false;
        first=false;
        last=now;
        for (size_t i=pending.size()-1; i>0; --i) pending[i]=pending[i-1];
        pending[0]=now;
        ping=Wire{}; ping.echo=now; ping.flags=seat?Inside:0;
        return true;
    }
    void invalidate() {
        // Forget unacknowledged requests as well, but retain the send rate limit.
        pending={}; state={}; arrival=0; rtt=0; minRtt=0; hasClock=false;
    }
    bool take(uint64_t from,const Wire& w,Tick now) {
        if (!from || from!=host || !inside || w.magic!=Magic || w.echo<=accepted || !fresh(now,w.echo,EchoTtl) ||
            std::find(pending.begin(),pending.end(),w.echo)==pending.end() ||
            (w.flags & ~Playing)!=Enabled) return false;
        if (w.track ? !validSong(w.track,w.album,w.pos,w.len) : (w.album || w.pos || w.len || (w.flags&Playing))) return false;

        const uint32_t sampleRtt=static_cast<uint32_t>(now-w.echo);
        if (!w.track) {
            state={}; arrival=now; accepted=w.echo; rtt=sampleRtt; minRtt=0; hasClock=false;
            return true;
        }

        const bool nextPlaying=(w.flags & Playing)!=0;
        // Echoes are measured only on the guest clock. Half RTT estimates the
        // return leg; smoothing filters asymmetric RTT spikes during playback.
        const uint32_t estPos=nextPlaying ? advance(w.pos,w.len,sampleRtt/2) : w.pos;
        uint32_t finalPos=estPos;

        const bool samePlaying=hasClock && state.track==w.track && state.album==w.album &&
                               ((state.flags & Playing)!=0) && nextPlaying &&
                               fresh(now,arrival,HoldTtl);
        // The measured end is terminal. Smoothing it backwards would keep a stale grant alive.
        if (samePlaying && estPos < w.len) {
            const uint32_t prevPos=advance(state.pos,state.len,now-arrival);
            const int64_t diff=static_cast<int64_t>(estPos)-static_cast<int64_t>(prevPos);
            const uint64_t delta=static_cast<uint64_t>(diff<0 ? -diff : diff);
            if (prevPos>=state.len || prevPos>=w.len || delta>=SeekSnapMs) {
                finalPos=estPos;
                minRtt=std::min(minRtt,sampleRtt);
            } else {
                if (sampleRtt<minRtt) minRtt=sampleRtt;
                else minRtt=std::min<uint32_t>(sampleRtt,minRtt+2);

                int64_t step=0;
                if (sampleRtt<=minRtt+CleanJitterMs) step=diff/2;
                else if (sampleRtt<=minRtt+MildJitterMs) step=diff/4;
                else step=diff/10;
                const int64_t blended=static_cast<int64_t>(prevPos)+step;
                finalPos=static_cast<uint32_t>(std::clamp<int64_t>(blended,0,static_cast<int64_t>(w.len)));
            }
        } else {
            minRtt=sampleRtt;
        }

        accepted=w.echo;
        arrival=now;
        rtt=sampleRtt;
        if (finalPos>=w.len) {
            state={}; minRtt=0; hasClock=false;
            return true;
        }
        state=w;
        state.pos=finalPos;
        hasClock=nextPlaying;
        return true;
    }
    void project(Tick now,Lane& lane) {
        lane.track=lane.album=0; lane.rtt=lane.position=lane.duration=0;
        lane.flags&=~(Enabled|Playing);
        if (!inside || !fresh(now,arrival,HoldTtl) || !state.track) {
            state={}; minRtt=0; hasClock=false;
            return;
        }
        // state.pos is already half-RTT compensated at arrival.
        const auto elapsed=(state.flags&Playing)? now-arrival:0;
        const auto pos=advance(state.pos,state.len,elapsed);
        if (pos>=state.len) {
            state={}; minRtt=0; hasClock=false;
            return;
        }
        lane.rtt=rtt; lane.position=pos; lane.duration=state.len; lane.track=state.track; lane.album=state.album;
        lane.flags|=state.flags;
    }
};

// Called on the game thread, also exercised against the offline Steam adapter.
// Commit membership before delivering packets from the new session.
struct Session {
    Station station{};
    Receiver receiver{};
    Role role=Role::Unknown;
    uint64_t host=0;
    bool guestWorld=false, enabled=false;
    void begin(bool inWorld,bool active,Role next,uint64_t id) {
        if (!inWorld || next==Role::Host) guestWorld=false;
        else if (next==Role::Guest) guestWorld=true;
        else if (guestWorld && next==Role::Offline) next=Role::Unknown;
        enabled=inWorld && active;
        if (!inWorld) { next=Role::Unknown; id=0; }
        if (!enabled || role!=next || host!=id) { station={}; receiver.reset(); }
        role=next; host=id;
        if (enabled) steam_receive();
    }
    void disconnect(uint64_t peer) {
        station.forget(peer);
        if (receiver.host==peer) receiver.reset();
    }
    void packet(uint64_t from,const Wire& w,Tick now,const Lane& media) {
        if (!enabled) return;
        if (role==Role::Host) {
            Wire reply;
            if (station.answer(from,w,now,media,reply) && !steam_send(from,&reply,sizeof(reply))) station.forget(from);
        } else if (role==Role::Guest && host==from) receiver.take(from,w,now);
    }
    Lane project(bool inside, Tick now, uint32_t connectedPeers = 0) {
        Lane data{};
        data.magic = Magic;
        data.stamp = now;
        data.role = static_cast<uint32_t>(role);
        data.tail[0] = AdapterVersion;
        if (inside) data.flags |= Inside;
        const uint32_t seated = (enabled && role == Role::Host) ? station.seatedCount(now) : 0u;
        const uint32_t peers = std::min<uint32_t>(connectedPeers, 64u);
        data.reserved = (seated & 0xFFu) | ((peers & 0xFFu) << 8);
        if (enabled && role == Role::Guest) {
            Wire ping;
            if (receiver.request(host, now, inside, ping) && !steam_send(host, &ping, sizeof(ping))) receiver.invalidate();
            receiver.project(now, data);
        } else if (seated > 0) data.flags |= Audience;
        return data;
    }
};
}
