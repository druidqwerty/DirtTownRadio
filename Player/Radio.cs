using System;
using System.Threading;
using System.Threading.Tasks;

namespace DirtRadio;

internal sealed class Radio
{
    private readonly Bridge bridge=new();
    private readonly Tuner tuner=new();
    private Mixer mixer=new();
    private Yandex? session;
    private volatile bool enabled,localMute,paused;
    private volatile int volume;
    private int skip;
    private volatile string status="Радио отключено", title="Яндекс Музыка", info="";
    private volatile Role role=Role.Waiting;
    private long audibleUntil;
    private Role lastRole=Role.Waiting;
    private long lastAction;
    private volatile bool mixerReady;
    private volatile bool controlled;
    private readonly object gate=new();
    public string Status=>status;
    public string Title=>title;
    public string Info=>info;
    public bool Enabled=>enabled;
    public bool IsHost=>role is Role.Host or Role.Solo;
    public bool Muted=>localMute;
    public bool Paused=>paused;
    public int Volume {get=>volume; set=>volume=Math.Clamp(value,0,100);}
    private static long Now=>Environment.TickCount64;

    public void Arm(){ if(enabled) return; paused=false; enabled=true; }
    public void Disable(){ enabled=false; Interlocked.Exchange(ref audibleUntil,0); }
    public void Mute()=>localMute=!localMute;
    public void Toggle(){if(enabled && IsHost) paused=!paused;}
    public void Next(){if(enabled && IsHost) Interlocked.Exchange(ref skip,1);}
    public int GamePid { get {lock(gate) return bridge.Pid;} }

    // Does not depend on the UI thread, SMTC call completion or incoming Steam messages.
    private async Task Watchdog(CancellationToken token)
    {
        bool lastMute=true;
        int lastVolume=-1;
        long revisit=0;
        while(!token.IsCancellationRequested) {
            try {
                var currentMixer=mixer;
                if(controlled) {
                    Frame frame;
                    lock(gate) frame=bridge.Read();
                    long now=Now;
                    bool live=frame.Fresh(now) && frame.Seated && role==frame.Role &&
                        (IsHost || (frame.HasProgram(now) && frame.Song==unchecked((ulong)Interlocked.Read(ref allowedSong))));
                    bool mute=!live || !enabled || localMute || paused || volume==0 || now>=Interlocked.Read(ref audibleUntil);
                    if(mute!=lastMute || volume!=lastVolume || now>=revisit) {
                        lastVolume=volume; lastMute=mute; revisit=now+400;
                        mixerReady=currentMixer.Set(lastVolume,mute);
                    }
                } else {revisit=0; lastVolume=-1;}
            } catch {mixerReady=false; mixer.Set(volume,true);}
            await Task.Delay(35).ConfigureAwait(false);
        }
    }
    private long allowedSong;
    private async Task StopPlayer()
    {
        Interlocked.Exchange(ref audibleUntil,0);
        controlled=false;
        if(session!=null) {
            mixer.Set(volume,true);
            try { await session.PauseAsync().WaitAsync(TimeSpan.FromSeconds(2)); } catch(TimeoutException) { }
        }
        mixer.Dispose(); mixer=new Mixer();
        session=null; mixerReady=false;
        lock(gate) bridge.Write(0);
        tuner.Reset(); lastRole=Role.Waiting; role=Role.Waiting; title="Яндекс Музыка"; info="";
        paused=false; Interlocked.Exchange(ref skip,0);
    }
    public async Task Run(CancellationToken token)
    {
        var watchdog=Watchdog(token);
        try {
            while(!token.IsCancellationRequested) {
                try {
                    if(!enabled) {
                        if(controlled || session!=null) await StopPlayer();
                        status="Радио отключено";
                    } else await Step();
                } catch (Exception) {
                    Disable(); status="Связь потеряна. Проверьте плеер и подключитесь заново.";
                    await StopPlayer();
                }
                await Task.Delay(enabled?115:220).ConfigureAwait(false);
            }
        } finally {
            Disable(); await watchdog; await StopPlayer();
            mixer.Dispose(); lock(gate) bridge.Dispose();
        }
    }
    private async Task Step()
    {
        lock(gate) {
            if(bridge.Open && !bridge.Read().Fresh(Now) && bridge.Pid!=0) Interlocked.Exchange(ref audibleUntil,0);
            bridge.Locate(Now);
        }
        if(!bridge.Open) {
            if(controlled) { Disable(); await StopPlayer(); }
            status="Жду Dirt Town с установленным радио"; return;
        }
        if(session==null) {
            session=await Yandex.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(3));
            if(session==null) { status="Нет медиасессии. Выберите скачанный трек и поставьте на паузу."; await Task.Delay(800); return; }
            controlled=true; mixerReady=mixer.Set(volume,true);
        }
        var track=await session.ReadAsync().WaitAsync(TimeSpan.FromSeconds(2));
        long now=Now;
        if(track==null || !enabled) { Disable(); await StopPlayer(); return; }
        Frame f=bridge.Read(); role=f.Fresh(now)?f.Role:Role.Waiting;
        if(lastRole!=role) { tuner.Reset(); lastRole=role; paused=false; Interlocked.Exchange(ref skip,0); }
        title=track.Artist.Length==0 ? track.Title : track.Artist+" — "+track.Title;
        var place=f.Fresh(now) && f.Seated ? "В машине" : "Вне машины";
        info=role switch { Role.Host=>"Хост",Role.Guest=>"Гость",Role.Solo=>"Один игрок",_=>"Ожидание" };
        info+="   /   "+place+(role==Role.Guest && f.Song!=0 ? $"   /   RTT {f.Rtt} мс":"");
        Decision d=tuner.Decide(f,track,now,paused);
        if(IsHost && Interlocked.Exchange(ref skip,0)!=0 && (f.Seated || f.Listeners)) d=new(Command.Next);
        var key=Tuner.Key(track);
        if(IsHost && Tuner.Valid(track) && mixerReady && d.Command is Command.Listen or Command.Relay)
            bridge.Write(now,key,(int)track.PositionMs,(int)track.DurationMs,true);
        else bridge.Write(now);
        if(!mixerReady) {
            Interlocked.Exchange(ref audibleUntil,0);
            if(track.Playing) await session.PauseAsync().WaitAsync(TimeSpan.FromSeconds(2));
            status="Нет отдельной аудиосессии Яндекс Музыки в микшере Windows"; return;
        }
        if(d.Command==Command.Listen) {
            Interlocked.Exchange(ref allowedSong,unchecked((long)key));
            Interlocked.Exchange(ref audibleUntil,now+380);
            status=localMute || volume==0 ? "Звук выключен" : $"В эфире   {TimeSpan.FromMilliseconds(track.PositionMs):m\\:ss}  /  {TimeSpan.FromMilliseconds(track.DurationMs):m\\:ss}";
            return;
        }
        Interlocked.Exchange(ref audibleUntil,0);
        status=d.Command switch {
            Command.Relay=>"Эфир для гостей • локально без звука",
            Command.Next or Command.Previous=>"Ищу песню хоста в очереди…",
            Command.Seek=>"Сверяю время с хостом…",
            Command.Missing=>"Песни нет. Выберите тот же плейлист и подключитесь заново.",
            _ when !Tuner.Valid(track)=>"Плеер не передал длительность или позицию трека",
            _ when paused=>"Эфир на паузе",
            _ when !f.Fresh(now) || role==Role.Waiting=>"Жду игровой сеанс",
            _ when !f.Seated=>"Звук включится в машине",
            _ when role==Role.Guest && !f.HasProgram(now)=>"Жду эфир хоста",
            _=>"Настраиваюсь…"
        };
        if(d.Command is Command.Quiet or Command.Relay || now-lastAction<260) return;
        if(d.Command==Command.Missing && !track.Playing) return;
        lastAction=now;
        if(!mixer.Set(volume,true) || !enabled) return;
        // Keep a rescan bounded even if the local queue doesn't contain the requested track.
        var operation=d.Command switch {
            Command.Start=>session.PlayAsync(), Command.Next=>session.NextAsync(), Command.Previous=>session.PreviousAsync(),
            Command.Seek=>session.SeekAsync(d.Target), _=>session.PauseAsync()
        };
        if(!await operation.WaitAsync(TimeSpan.FromSeconds(2))) status="Плеер не принял команду. Проверьте очередь и медиаклавиши.";
    }
}
