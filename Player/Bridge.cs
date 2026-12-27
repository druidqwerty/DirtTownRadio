using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace DirtRadio;

internal enum Role : uint { Solo, Host, Guest, Waiting }
internal readonly record struct Frame(long Stamp, Role Role, uint Flags, ulong Song, int Position, int Length, int Rtt,
    ulong Album=0, int SeatedListeners=0, int ConnectedPeers=0, uint AdapterVersion=0, bool RelayGrace=false)
{
    public bool Seated => (Flags & 4)!=0;
    public bool Listeners => (Flags & 8)!=0;
    public bool Playing => (Flags & 2)!=0;
    public bool Fresh(long now) => Stamp > 0 && now >= Stamp && now-Stamp <= 600;
    public long Target(long now) => Position+(Playing ? Math.Max(0, now-Stamp) : 0);
    public bool HasProgram(long now) => Fresh(now) && Seated && Role==Role.Guest && (Flags & 3)==3 &&
        Track.Ids(Song,Album) && Length is >=1000 and <=86400000 && Position>=0 && Target(now)<Length;
    // Only the host can keep the programme running silently. RelayGrace is never read from the wire.
    public bool NeedsHost => Role is Role.Host or Role.Solo &&
        (Seated || (Role==Role.Host && (Listeners || SeatedListeners>0 || RelayGrace)));
}

internal sealed class Bridge : IDisposable
{
    internal const uint Magic=0x32525444;
    private readonly int preferredPid;
    private MemoryMappedFile? map;
    private MemoryMappedViewAccessor? io;
    private Process? game;
    private long nextScan;
    private int serial;
    public Bridge(int preferredPid=0) => this.preferredPid=preferredPid>0?preferredPid:0;
    public int Pid => game?.Id ?? 0;
    public bool Exited => game?.HasExited==true;

    public void Locate(long now)
    {
        if(game!=null || now<nextScan) return;
        nextScan=now+1200;
        if(preferredPid>0) {
            Process? target=null;
            try {
                target=Process.GetProcessById(preferredPid);
                if(target.HasExited || !string.Equals(target.ProcessName,"dirttown",StringComparison.OrdinalIgnoreCase)) return;
                map=MemoryMappedFile.OpenExisting(@"Local\DirtTownRadio.v2."+preferredPid,MemoryMappedFileRights.ReadWrite);
                io=map.CreateViewAccessor(0,128,MemoryMappedFileAccess.ReadWrite);
                game=target;
            } catch (Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Win32Exception) { Dispose(); }
            finally { if(target!=null && target!=game) target.Dispose(); }
            return;
        }
        var list=Process.GetProcessesByName("dirttown");
        try {
            if(list.Length!=1) return;
            var target=list[0];
            map=MemoryMappedFile.OpenExisting(@"Local\DirtTownRadio.v2."+target.Id,MemoryMappedFileRights.ReadWrite);
            io=map.CreateViewAccessor(0,128,MemoryMappedFileAccess.ReadWrite);
            game=target;
        } catch (Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) { Dispose(); }
        finally { foreach(var p in list) if(p!=game) p.Dispose(); }
    }
    public Frame Read() => Read(out _);
    public Frame Read(out bool busy)
    {
        busy = false;
        return io==null || game==null || game.HasExited ? default : Snapshot(io, out busy);
    }
    internal static Frame Snapshot(MemoryMappedViewAccessor view) => Snapshot(view, out _);
    internal static Frame Snapshot(MemoryMappedViewAccessor view, out bool busy)
    {
        busy = false;
        for(int i=0;i<4;++i) {
            int seq=view.ReadInt32(0);
            Thread.MemoryBarrier();
            if((seq&1)!=0) continue;
            if(view.ReadUInt32(4)!=Magic) return default;
            uint packed=view.ReadUInt32(44);
            int seatedListeners=(int)(packed & 0xFFu);
            int connectedPeers=(int)((packed >> 8) & 0xFFu);
            uint adapterVersion=view.ReadUInt32(56);
            var frame=new Frame(view.ReadInt64(8),(Role)view.ReadUInt32(36),view.ReadUInt32(32),view.ReadUInt64(16),
                                view.ReadInt32(24),view.ReadInt32(28),view.ReadInt32(40),view.ReadUInt64(48),
                                seatedListeners,connectedPeers,adapterVersion);
            Thread.MemoryBarrier();
            if(view.ReadInt32(0)==seq) return frame.Role<=Role.Waiting ? frame : default;
        }
        // A writer in flight is not a session teardown. Never issue an audio grant for this read.
        busy = true;
        return default;
    }
    public void Write(long now,Role role=Role.Waiting,Track? song=null)
    {
        if(io!=null) Publish(io,ref serial,now,role,song);
    }
    internal static void Publish(MemoryMappedViewAccessor view,ref int serial,long now,Role role,Track? t)
    {
        if(now<=0 || role!=Role.Host || t is not { Valid:true, Playing:true, AuthRequired:false }) t=null;
        // The game owns the mapping and can outlive several remotes. Continue the
        // shared sequence, even after a crash left an odd value. Never reuse the
        // last completed generation when the new remote starts at serial zero.
        serial = view.ReadInt32(64) & ~1;
        view.Write(64,unchecked(++serial)); Thread.MemoryBarrier();
        view.Write(68,Magic); view.Write(72,now); view.Write(80,t?.Id ?? 0UL);
        view.Write(88,t?.Position ?? 0); view.Write(92,t?.Duration ?? 0);
        view.Write(96,now==0?0:t!=null?3:1); view.Write(100,(uint)role); view.Write(112,t?.Album ?? 0UL);
        Thread.MemoryBarrier(); view.Write(64,unchecked(++serial));
    }
    public void Dispose()
    {
        Write(0); io?.Dispose(); io=null; map?.Dispose(); map=null; game?.Dispose(); game=null;
    }
}
