using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace DirtRadio;

internal enum Role : uint { Solo, Host, Guest, Waiting }
internal readonly record struct Frame(long Stamp, Role Role, uint Flags, ulong Song, int Position, int Length, int Rtt)
{
    public bool Seated => (Flags & 4)!=0;
    public bool Listeners => (Flags & 8)!=0;
    public bool Playing => (Flags & 2)!=0;
    public bool Fresh(long now) => Stamp > 0 && now >= Stamp && now-Stamp <= 600;
    public long Target(long now) => Position+(Playing ? Math.Max(0, now-Stamp) : 0);
    public bool HasProgram(long now) => Fresh(now) && Seated && Role==Role.Guest && (Flags & 3)==3 &&
        Song!=0 && Length is >=1000 and <=86400000 && Position>=0 && Target(now)<Length;
}

internal sealed class Bridge : IDisposable
{
    private const uint Magic=0x31525444;
    private MemoryMappedFile? map;
    private MemoryMappedViewAccessor? io;
    private Process? game;
    private long nextScan;
    private int serial;
    public bool Open => io!=null;
    public int Pid => game?.Id ?? 0;

    public void Locate(long now)
    {
        if(game!=null && !game.HasExited) return;
        Dispose();
        if(now<nextScan) return;
        nextScan=now+1500;
        var list=Process.GetProcessesByName("dirttown");
        try {
            if(list.Length!=1) return;
            var target=list[0];
            map=MemoryMappedFile.OpenExisting(@"Local\DirtTownRadio.v1."+target.Id,MemoryMappedFileRights.ReadWrite);
            io=map.CreateViewAccessor(0,128,MemoryMappedFileAccess.ReadWrite);
            game=target;
        } catch (Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) { Dispose(); }
        finally { foreach(var p in list) if(p!=game) p.Dispose(); }
    }
    public Frame Read()
    {
        if(io==null || game==null || game.HasExited) return default;
        for(int i=0;i<4;++i) {
            var seq=io.ReadInt32(0);
            Thread.MemoryBarrier();
            if((seq&1)!=0 || io.ReadUInt32(4)!=Magic) continue;
            var frame=new Frame(io.ReadInt64(8),(Role)io.ReadUInt32(36),io.ReadUInt32(32),io.ReadUInt64(16),
                                io.ReadInt32(24),io.ReadInt32(28),io.ReadInt32(40));
            Thread.MemoryBarrier();
            if(io.ReadInt32(0)==seq) return frame;
        }
        return default;
    }
    public void Write(long now, ulong key=0, int pos=0, int duration=0, bool playing=false)
    {
        if(io==null) return;
        io.Write(64,++serial); Thread.MemoryBarrier();
        io.Write(68,Magic); io.Write(72,now); io.Write(80,key); io.Write(88,pos); io.Write(92,duration);
        io.Write(96,now==0?0:playing?3:1);
        Thread.MemoryBarrier(); io.Write(64,++serial);
    }
    public void Dispose()
    {
        Write(0); io?.Dispose(); io=null; map?.Dispose(); map=null; game?.Dispose(); game=null;
    }
}
