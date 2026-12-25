namespace DirtRadio;

// One short-lived grant tied to a single player document, process, role and song.
// This gate and the dedicated browser mute run on the same WinForms thread. No system mixer writes.
internal sealed class Mixer
{
    private int pid,document,level;
    private long until;
    private Role role;
    private ulong song,album;
    public void Revoke()=>until=0;
    public void Grant(int process,int epoch,Frame frame,Track t,int volume,long now)
    {
        Revoke();
        if(!t.Valid || !t.Playing || !t.Level || !frame.Fresh(now) || !frame.Seated || process<=0 || volume is <1 or >100) return;
        pid=process;document=epoch;role=frame.Role;song=t.Id;album=t.Album;level=volume;
        until=now+330;
    }
    public void UpdateVolume(int newVolume)
    {
        if(newVolume is <1 or >100) {Revoke();return;}
        if(until>0) level=newVolume;
    }
    public bool Extend(int process,int epoch,Frame frame,Track t,int volume,long now)
    {
        if(until<=0 || now>=until || pid!=process || document!=epoch || role!=frame.Role || song!=t.Id || album!=t.Album ||
           !t.Valid || !t.Playing || !frame.Fresh(now) || !frame.Seated || volume is <1 or >100) return false;
        level=volume;
        until=now+330;
        return true;
    }
    public bool CanHear(int process,int epoch,Frame f,long now,int volume,bool enabled,bool muted,bool paused)
    {
        if(!enabled || muted || paused || now>=until || pid!=process || epoch!=document || role!=f.Role ||
           volume!=level || !f.Fresh(now) || !f.Seated) return false;
        return f.Role is Role.Host or Role.Solo || (f.HasProgram(now) && f.Song==song && (f.Album==0 || f.Album==album));
    }
}
