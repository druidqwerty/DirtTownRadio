namespace DirtRadio;

// The station runs on the host's clock, not on the driver's speaker. Carry only a
// short, local handover across the seat change or one missed listener update. The
// native protocol still sends a song only in response to a seated guest's ping.
internal sealed class HostStation
{
    private const int HandoverMs = 2500;
    internal const int SampleLifetimeMs = 750;
    private long lastAudience;
    private Track? programme;
    private long stamp;

    public void Reset()
    {
        lastAudience = 0;
        Clear();
    }

    public Frame Observe(Frame f, long now)
    {
        if (f.Role != Role.Host || !f.Fresh(now)) {
            Reset();
            return f;
        }
        if (f.ConnectedPeers == 0) lastAudience = 0;
        else if (f.Seated || f.Listeners || f.SeatedListeners > 0) lastAudience = f.Stamp;
        return f with { RelayGrace = !f.NeedsHost && lastAudience > 0 && now >= lastAudience && now - lastAudience <= HandoverMs };
    }

    public void Clear() { programme = null; stamp = 0; }
    public void Sample(Frame f, Track t, Command decision, long sampledAt)
    {
        if (f.Role == Role.Host && f.NeedsHost && decision is Command.Listen or Command.Relay &&
            t.Valid && t.Playing && !t.AuthRequired) {
            programme = t;
            stamp = sampledAt;
        } else Clear();
    }

    // A late renderer response cannot grant sound or refresh the station clock.
    // Keep only the original (expiring) measurement, never an explicit stop/change.
    public void LateSample(Frame frame, Track? observed, long now)
    {
        if (!frame.Fresh(now) || frame.Role != Role.Host || !frame.NeedsHost || !Live(now) ||
            (observed != null && (!observed.Playing || observed.AuthRequired || observed.Id != programme!.Id ||
             observed.Album != programme.Album || !observed.Valid))) Clear();
    }

    // Never extend an old song by writing the current timestamp to it.
    public bool Live(long now) => programme != null && now >= stamp && now - stamp <= SampleLifetimeMs &&
        programme.Position + now - stamp < programme.Duration;

    public (long Stamp, Track? Track) Output(Frame f, long now, bool ready, bool paused)
    {
        if (!ready || paused || !f.Fresh(now) || f.Role != Role.Host || !f.NeedsHost || !Live(now)) Clear();
        return programme == null ? (now, null) : (stamp, programme);
    }
}

// The only actions that may be sent after awaiting a browser call are those still
// authorised by the latest game frame. A delayed Pause must not stop a new song.
internal static class StationControl
{
    internal static bool CanSend(Command command, Frame from, Frame latest, long now, bool paused, bool guestConfirmed)
    {
        if (!latest.Fresh(now) || latest.Role != from.Role) return false;
        if (latest.Role is Role.Solo or Role.Host) {
            if (command == Command.Pause) return paused || !latest.NeedsHost;
            return latest.NeedsHost && (!paused || command is Command.Next or Command.Previous);
        }
        if (latest.Role == Role.Waiting) return command == Command.Pause;
        if (!guestConfirmed || from.Song != latest.Song || from.Album != latest.Album) return false;
        if (command == Command.Pause) return from.Seated == latest.Seated && from.Playing == latest.Playing;
        return latest.HasProgram(now);
    }
}
