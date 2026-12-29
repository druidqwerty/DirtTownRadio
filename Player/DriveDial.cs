using System;

namespace DirtRadio;

// The dial represents a verified, moving recording, not an arbitrary page or a predicted position.
// Revision also distinguishes A → B → A during a single mouse gesture.
internal readonly record struct DialTarget(ulong Id, ulong Album, int Duration, Role Source, int Revision)
{
    public bool IsLeader => Source is Role.Host or Role.Solo;
}

internal readonly record struct DialSeek(DialTarget Track, int Position, long RequestedAt);

internal sealed class DriveDial
{
    internal const int LifetimeMs = 650;
    private DialTarget? target;
    private DialSeek? pending;
    private long stamp;
    private int revision;

    public void Clear()
    {
        target = null;
        pending = null;
    }

    public bool HasRequest => pending.HasValue;
    public DialTarget? Current(long now) => now >= stamp && now - stamp <= LifetimeMs ? target : null;

    public void Observe(Frame frame, Track track, Command route, long sampledAt)
    {
        if (!track.Valid || !track.Playing || track.AuthRequired ||
            route is not (Command.Listen or Command.Relay) || frame.Role == Role.Waiting) {
            Clear();
            return;
        }
        if (Current(sampledAt) is not { } last || last.Id != track.Id || last.Album != track.Album ||
            last.Source != frame.Role || last.Duration != track.Duration) {
            pending = null;
            target = new DialTarget(track.Id, track.Album, track.Duration, frame.Role, unchecked(++revision));
        }
        stamp = sampledAt;
    }

    public bool Request(DialTarget drawn, int position, long now)
    {
        if (!drawn.IsLeader || drawn != Current(now) || position < 0 || position >= drawn.Duration) return false;
        pending = new DialSeek(drawn, position, now); // Coalesce scrubbing; never queue a stream of browser calls.
        return true;
    }

    // Called once after the next successful sample, immediately before dispatch. No retry
    // on a stale seat, a host handover, a new document, or an unknown browser outcome.
    public DialSeek? Take(Frame latest, long now, bool paused)
    {
        var request = pending;
        pending = null;
        if (request is not { } seek || paused || now < seek.RequestedAt || now - seek.RequestedAt > LifetimeMs ||
            !latest.Fresh(now) || !latest.NeedsHost || latest.Role != seek.Track.Source || seek.Track != Current(now))
            return null;
        return seek;
    }

    public static int? PositionAt(int x, int width, int padding, int duration)
    {
        int span = width - 2 * padding;
        if (span <= 0 || padding < 0 || x < padding || x > width - padding || duration is < 1000 or > 86400000) return null;
        // Avoid accidentally hitting Next at the right edge of a quantized web slider.
        return Math.Min((int)Math.Round((x - padding) * (double)duration / span), LastPosition(duration));
    }

    public static int LastPosition(int duration) => duration - Math.Min(1000, duration / 10);
    public static string Clock(int ms) => ms >= 3600000 ? $"{ms / 3600000}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}" : $"{ms / 60000}:{ms / 1000 % 60:00}";
}
