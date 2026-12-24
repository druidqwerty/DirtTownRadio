using System;

namespace DirtRadio;

internal sealed record Track(ulong Id, ulong Album, int Position, int Duration, bool Playing, string Title,
    bool Reliable=true, bool Level=true, bool Superb=false, bool Ready=true, ulong Page=0, ulong PageAlbum=0, int Observed=-1)
{
    public static bool Ids(ulong id,ulong album) => id is >0 and <=999999999999 && album<=999999999999;
    public bool Valid => Ids(Id,Album) && Reliable && Duration is >=1000 and <=86400000 && Position>=0 && Position<Duration;
    public bool Matches(Frame f) => Id==f.Song && (f.Album==0 || Album==f.Album);
    public bool PageMatches(Frame f) => Page==f.Song && (f.Album==0 || PageAlbum==f.Album);
}
internal enum Command { Quiet, Pause, Start, Next, Open, Select, Seek, Listen, Relay, Missing }
internal readonly record struct Decision(Command Command, long Target=0);

// Decisions have no side effects. Only the UI thread may commit an action, after re-reading the game frame.
internal sealed class Tuner
{
    private ulong seen,album,target,targetAlbum,held;
    private long anchor,lastMovement,lastRequest,selectionAt,firstRequest;
    private int position,attempts;
    private bool active,manual;
    public bool Paused=>manual;
    public bool NextPending {get;private set;}
    public void Next()=>NextPending=true;
    public void Toggle() {manual=!manual;held=manual?0:seen;lastRequest=0;}
    public void ResetTarget() {target=targetAlbum=0;attempts=0;firstRequest=selectionAt=lastRequest=0;ResetMotion();}
    private void ResetMotion(){anchor=lastMovement=0;position=0;}
    private bool Moving(Track t,long now)
    {
        if(!t.Valid || !t.Playing) {ResetMotion();return false;}
        // An extrapolated browser timestamp is not proof that buffering has ended.
        int actual=t.Observed<0?t.Position:t.Observed;
        if(anchor==0 || actual<position || actual-position>now-anchor+500) {
            anchor=now;position=actual;lastMovement=0;return false;
        }
        if(actual>position) {lastMovement=anchor=now;position=actual;}
        return lastMovement>0 && now-lastMovement<=1150;
    }
    public void Sent(Command cmd,long now)
    {
        lastRequest=now;
        if(cmd==Command.Next) {NextPending=false;manual=false;}
        if(cmd is Command.Open or Command.Select) {
            if(firstRequest==0) firstRequest=now;
            if(cmd==Command.Select) {attempts++;selectionAt=now;}
            else selectionAt=0;
        }
        if(cmd is Command.Seek or Command.Next or Command.Start or Command.Open or Command.Select) ResetMotion();
    }
    public Decision Decide(Frame f,Track t,long now)
    {
        var changed=t.Id!=seen || t.Album!=album;
        if(changed) {seen=t.Id;album=t.Album; ResetMotion();}
        bool moving=Moving(t,now);
        Decision quiet=new(Command.Quiet);
        Decision stop=new(t.Playing && (lastRequest==0 || now-lastRequest>=350)?Command.Pause:Command.Quiet);
        bool cooled=lastRequest==0 || now-lastRequest>=650;
        if(!f.Fresh(now) || f.Role==Role.Waiting) {
            if(t.Playing && !manual && t.Id!=0) held=t.Id;
            active=false;ResetMotion();return stop;
        }
        if(f.Role is Role.Solo or Role.Host) {
            if(!f.NeedsHost) {
                if(t.Playing && !manual && t.Id!=0) held=t.Id;
                active=false;ResetMotion();return stop;
            }
            if(NextPending && cooled && t.Id!=0) return new(Command.Next);
            if(manual) return stop;
            if(!t.Playing) {
                if(active && !changed && held==0) manual=true; // the host paused in the official player
                active=false;
                return held!=0 && held==t.Id && cooled ? new(Command.Start) : quiet;
            }
            held=0;active=true;
            if(!moving) return quiet;
            return new(f.Seated?Command.Listen:Command.Relay);
        }
        NextPending=false;held=0;active=manual=false;
        if(!f.HasProgram(now)) {ResetMotion();return stop;}
        if(target!=f.Song || targetAlbum!=f.Album) {
            ResetTarget();target=f.Song;targetAlbum=f.Album;cooled=true;moving=false;
        }
        if(!t.Matches(f)) {
            if(!t.Ready) return quiet;
            if(firstRequest!=0 && (now-firstRequest>15000 || attempts>=2 && now-selectionAt>4000)) return new(Command.Missing);
            if(!t.PageMatches(f)) return firstRequest==0 ? new(Command.Open) : quiet;
            if(attempts>=2 || selectionAt!=0 && now-selectionAt<4500) return quiet;
            return new(Command.Select);
        }
        if(t.Duration>0 && Math.Abs(t.Duration-f.Length)>850) return new(Command.Missing);
        var desired=f.Target(now);
        if(desired>=f.Length-400 || (t.Valid && t.Position>=t.Duration-400 && desired>=f.Length-700)) return stop;
        if(!t.Playing) return cooled ? new(Command.Start) : quiet;
        if(!t.Valid) return quiet;
        if(Math.Abs(desired-t.Position)>220) return cooled ? new(Command.Seek,desired) : quiet;
        return moving?new(Command.Listen):quiet;
    }
}
