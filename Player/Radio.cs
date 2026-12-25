using System;
using System.Globalization;
using System.Threading.Tasks;

namespace DirtRadio;

internal sealed class Radio
{
    private readonly Bridge bridge;
    private readonly Mixer mixer=new();
    private Tuner tuner=new();
    public Radio(int preferredPid=0) => bridge=new Bridge(preferredPid);
    private Yandex? player;
    private long heartbeat,nextRead,nextAttempt;
    private int boundPid,volume,serial;
    private bool sampling;
    private Role role=Role.Waiting;
    private Track? broadcast;
    private long sampledAt;
    private static long Now=>Environment.TickCount64;
    public string Status {get;private set;}="Войдите в Яндекс Музыку в окне радио";
    public string Title {get;private set;}="Яндекс Музыка";
    public string Info {get;private set;}="";
    public bool Enabled {get;private set;}
    public bool IsHost=>role is Role.Host or Role.Solo;
    public bool Muted {get;private set;}
    public bool Paused=>tuner.Paused;
    public int Volume {get=>volume;set {volume=Math.Clamp(value,0,100);Silence();}}
    public int GamePid=>boundPid;
    public Yandex? Player=>player;
    public bool Ready=>player?.Active==true;

    public async Task ShowPlayer()
    {
        if(player!=null) {player.Show();player.WindowState=System.Windows.Forms.FormWindowState.Normal;return;}
        var next=new Yandex();player=next;
        next.InvalidatedPlayer+=()=>{if(player==next){mixer.Revoke();broadcast=null;}};
        next.FormClosed+=(_,_)=>{if(player==next){player=null;Disconnect("Плеер закрыт");}};
        try {
            next.Show(); Status="Войдите в свою библиотеку в окне Яндекса";
            await next.InitializeAsync();
        } catch (Exception) {
            if(player==next) Disconnect("Не удалось открыть Яндекс Музыку. Проверьте WebView2.");
        }
    }
    public void Arm()
    {
        if(Enabled || !Ready) return;
        ++serial; Enabled=true; tuner=new Tuner(); Status="Жду Dirt Town с установленным радио v2";
        nextRead=nextAttempt=0; broadcast=null;heartbeat=0;
    }
    public void Disconnect(string reason="Радио отключено")
    {
        ++serial; Enabled=false; mixer.Revoke();broadcast=null;
        var current=player;player=null;
        try {current?.Silence();} catch (Exception) { /* Destroy the entire view even if mute failed. */ }
        finally {current?.Dispose();}
        bridge.Dispose();boundPid=0;role=Role.Waiting;tuner=new Tuner();
        Title="Яндекс Музыка";Info="";Status=reason;
    }
    private void Silence(){ mixer.Revoke();player?.Silence(); }
    public void Mute(){Muted=!Muted;if(Muted) Silence();}
    public void Toggle(){if(Enabled && IsHost) {tuner.Toggle();Silence();broadcast=null;bridge.Write(Now,role);}}
    public void Next(){if(Enabled && IsHost) tuner.Next();}

    // Pulse always runs on the UI thread, even when the previous browser operation is pending.
    public void Pulse()
    {
        if(!Enabled || player==null) return;
        try {
            long now=Now;
            bridge.Locate(now);
            if(bridge.Exited || boundPid!=0 && bridge.Pid!=boundPid) {Disconnect("Игра закрыта. Подключите радио заново.");return;}
            var f=bridge.Read();now=Now;
            if(!f.Fresh(now)) {
                Silence(); broadcast=null;bridge.Write(0);
                if(boundPid!=0 && now-heartbeat>3500) { Disconnect("Потеряна связь с игрой. Подключите радио заново.");return; }
                Status="Нет кадра игры. Проверьте установку WINMM.dll версии 2.";return;
            }
            boundPid=bridge.Pid;heartbeat=now;
            if(role!=f.Role) {
                Silence(); broadcast=null;role=f.Role;tuner.ResetTarget();++serial;nextAttempt=0;
            }
            var where=f.Seated?"В машине":"Вне машины";
            Info=role switch {Role.Host=>"Хост",Role.Guest=>"Гость",Role.Solo=>"Один игрок",_=>"Ожидание"};
            Info+="   /   "+where+(role==Role.Guest && f.Song!=0 ? $"   /   RTT {f.Rtt} мс":"");
            if(!Ready || !mixer.CanHear(boundPid,player.Generation,f,now,volume,Enabled,Muted,Paused)) Silence();
            if(!Ready || !f.NeedsHost || Paused || now-sampledAt>350) broadcast=null;
            if(broadcast==null) bridge.Write(now,role);else bridge.Write(sampledAt,role,broadcast);
            if(!Ready) { Status="Жду официальный плеер Яндекса…";return; }
            if(!sampling && now>=nextRead) {nextRead=now+95; _=Sample(player,serial,player.Generation);}
        } catch (Exception) {Disconnect("Связь с радио потеряна. Подключитесь заново.");}
    }
    private bool Same(Yandex p,int run,int epoch) => Enabled && player==p && run==serial && !p.IsDisposed && epoch==p.Generation && p.Active;
    private async Task Sample(Yandex p,int run,int epoch)
    {
        sampling=true;
        try {
            int requested=volume;
            long started=Now;
            var t=await p.Read(requested);
            if(!Same(p,run,epoch) || requested!=volume) return;
            long now=Now;
            var f=bridge.Read();
            if(!f.Fresh(now) || f.Role!=role || now-started>300 || t==null) {
                broadcast=null;Silence();Status="Нет свежих данных игры или плеера";return;
            }
            Title=string.IsNullOrWhiteSpace(t.Title)?"Яндекс Музыка":t.Title;
            var d=tuner.Decide(f,t,now);
            bool live=d.Command is Command.Listen or Command.Relay;
            sampledAt=started+(now-started)/2;
            broadcast=role==Role.Host && live && !Paused && f.NeedsHost?t:null;
            if(broadcast==null) bridge.Write(now,role);else bridge.Write(sampledAt,role,broadcast);
            if(d.Command==Command.Listen && t.Level && !Muted && volume>0 && !Paused) {
                mixer.Grant(boundPid,epoch,f,t,requested,now);
                if(mixer.CanHear(boundPid,epoch,bridge.Read(),Now,volume,Enabled,Muted,Paused)) p.AllowSound(epoch);
                else Silence();
            } else Silence();
            Status=d.Command switch {
                Command.Listen when !t.Level=>"Не удалось подтвердить громкость. Звук закрыт.",
                Command.Listen when Muted || volume==0=>"Звук выключен",
                Command.Listen=>$"В эфире   {TimeSpan.FromMilliseconds(t.Position):m\\:ss} / {TimeSpan.FromMilliseconds(t.Duration):m\\:ss}",
                Command.Relay=>"Эфир для гостей • у вас без звука",
                Command.Open or Command.Select=>"Открываю трек хоста в Яндекс Музыке…",
                Command.Next=>"Переключаю трек…",
                Command.Seek=>"Сверяю время с хостом…",
                Command.Missing=>"Трек не подтверждён. Проверьте доступ в плеере.",
                _ when role==Role.Waiting=>"Жду игровой сеанс",
                _ when Paused=>"Эфир на паузе",
                _ when !f.Seated && !f.Listeners=>"Звук включится в машине",
                _ when role==Role.Guest && !f.HasProgram(now)=>"Жду эфир хоста",
                _ when role==Role.Guest && !t.Matches(f)=>"Жду точный трек. При необходимости нажмите «Слушать» в плеере.",
                _ when t.Id==0 || !t.Playing=>"Выберите трек в окне Яндекс Музыки",
                _ when !t.Reliable=>"Жду подтверждения позиции плеера",
                _=>"Настраиваюсь…"
            };
            if(live || d.Command is Command.Quiet or Command.Missing || now<nextAttempt) return;
            // No await between the last authoritative sample and dispatching one whitelisted control.
            var last=bridge.Read();
            if(!Same(p,run,epoch) || !last.Fresh(Now) || last.Role!=role || (d.Command!=Command.Pause &&
               (IsHost ? !last.NeedsHost : !last.HasProgram(Now) || last.Song!=f.Song || last.Album!=f.Album))) return;
            if(d.Command==Command.Open) {tuner.Sent(d.Command,now);p.OpenTrack(last);return;}
            ulong id=d.Command==Command.Select?last.Song:t.Id;
            ulong album=d.Command==Command.Select?last.Album:t.Album;
            bool sent=await p.Act(d.Command,id,album,d.Target);
            if(!Same(p,run,epoch)) return;
            if(sent) tuner.Sent(d.Command,now);
            else {nextAttempt=now+900;Status="Команда не подтверждена. Проверьте доступ и управление в плеере.";}
        } catch (Exception) {
            if(Enabled && player==p && serial==run && p.Generation==epoch) Disconnect("Плеер не отвечает. Подключите радио заново.");
        } finally {sampling=false;}
    }
}
