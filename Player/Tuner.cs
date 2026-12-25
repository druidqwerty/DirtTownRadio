using System;

namespace DirtRadio;

internal sealed record Track(
    ulong Id,
    ulong Album,
    int Position,
    int Duration,
    bool Playing,
    string Title,
    bool Reliable = true,
    bool Level = true,
    bool Superb = false,
    bool Ready = true,
    ulong Page = 0,
    ulong PageAlbum = 0,
    int Observed = -1,
    string Artist = "",
    bool Liked = false,
    bool AuthRequired = false)
{
    public static bool Ids(ulong id, ulong album) => id is > 0 and <= 999999999999 && album <= 999999999999;
    public bool Valid => Ids(Id, Album) && Reliable && Duration is >= 1000 and <= 86400000 && Position >= 0 && Position < Duration;
    public bool Matches(Frame f) => Id == f.Song && (f.Album == 0 || Album == f.Album);
    public bool PageMatches(Frame f) => Page == f.Song && (f.Album == 0 || PageAlbum == f.Album);
    public string DisplayTitle
    {
        get
        {
            string title = Title?.Trim() ?? string.Empty;
            string artist = Artist?.Trim() ?? string.Empty;
            if (title.Length == 0) return "Яндекс Музыка";
            return artist.Length > 0 ? $"{artist} — {title}" : title;
        }
    }
}

internal enum Command { Quiet, Pause, Start, Next, Previous, Like, Open, Select, Seek, Listen, Relay, Missing }

internal enum SyncState { Idle, Synced, Adjusting, Buffering, Desynced, Missing, Waiting }

internal readonly record struct Decision(Command Command, long Target = 0);

// Decisions have no side effects on the player. Only the UI thread may commit an action, after re-reading the game frame.
internal sealed class Tuner
{
    private const int InitialDriftThresholdMs = 220;
    private const int DeadbandMs = 350;
    private const int SoftDriftThresholdMs = 550;
    private const int HardDriftThresholdMs = 1200;
    private const int MinSeekBackoffMs = 1500;
    private const int MaxSeekBackoffMs = 2500;
    private const int StallTimeoutMs = 4000;
    private const int StallCooldownMs = 5000;
    private const int MaxStallRecoveries = 2;
    private const int MaxSelectAttempts = 3;
    private const int MissingTimeoutMs = 20000;

    private ulong seen, album, target, targetAlbum, held;
    private long anchor, lastMovement, lastRequest, selectionAt, firstRequest;
    private long lastSeekAt, stableListenSince, stallSince, lastStallRecoveryAt;
    private int position, attempts, driftStreak, consecutiveSeeks, stallObserved = -1, stallRecoveryAttempts;
    private bool active, manual, inSync, stallRecoveryPending, awaitingStallRestart;

    public bool Paused => manual;
    public bool NextPending { get; private set; }
    public bool PreviousPending { get; private set; }
    public SyncState Health { get; private set; } = SyncState.Idle;
    public int DriftMs { get; private set; }
    public bool ForceResyncPending { get; private set; }

    public void Next() => NextPending = true;
    public void Previous() => PreviousPending = true;

    public void RequestResync()
    {
        ForceResyncPending = true;
        lastRequest = 0;
        lastSeekAt = 0;
        consecutiveSeeks = 0;
        driftStreak = 0;
        firstRequest = 0;
        selectionAt = 0;
        attempts = 0;
        stallSince = 0;
        stallRecoveryAttempts = 0;
        stallRecoveryPending = false;
        awaitingStallRestart = false;
    }

    public void Toggle()
    {
        manual = !manual;
        held = manual ? 0 : seen;
        lastRequest = 0;
    }

    public void PrepareHostNavigation()
    {
        active = false;
        manual = false;
        held = 0;
        ResetMotion();
    }

    public void ResetTarget()
    {
        target = targetAlbum = 0;
        attempts = 0;
        firstRequest = selectionAt = lastRequest = 0;
        lastSeekAt = stableListenSince = 0;
        inSync = false;
        driftStreak = 0;
        consecutiveSeeks = 0;
        stallObserved = -1;
        stallSince = 0;
        stallRecoveryAttempts = 0;
        lastStallRecoveryAt = 0;
        stallRecoveryPending = false;
        awaitingStallRestart = false;
        ResetMotion();
    }

    private void ResetMotion()
    {
        anchor = lastMovement = 0;
        position = 0;
    }

    private bool Moving(Track t, long now)
    {
        if (!t.Valid || !t.Playing) { ResetMotion(); return false; }
        // An extrapolated browser timestamp is not proof that buffering has ended.
        int actual = t.Observed < 0 ? t.Position : t.Observed;
        if (anchor == 0 || actual < position || actual - position > now - anchor + 500) {
            anchor = now; position = actual; lastMovement = 0; return false;
        }
        if (actual > position) { lastMovement = anchor = now; position = actual; }
        return lastMovement > 0 && now - lastMovement <= 1150;
    }

    public void Sent(Command cmd, long now)
    {
        if (cmd == Command.Like) return;
        lastRequest = now;
        if (cmd == Command.Next) { NextPending = false; manual = false; }
        if (cmd == Command.Previous) { PreviousPending = false; manual = false; }
        if (cmd == Command.Pause && stallRecoveryPending) {
            stallRecoveryPending = false;
            stallRecoveryAttempts++;
            lastStallRecoveryAt = now;
            stallSince = 0;
            stallObserved = -1;
            awaitingStallRestart = true;
            inSync = false;
            ForceResyncPending = true;
            ResetMotion();
        }
        if (cmd == Command.Start) {
            awaitingStallRestart = false;
        }
        if (cmd == Command.Seek) {
            ForceResyncPending = false;
            driftStreak = 0;
            lastSeekAt = now;
            consecutiveSeeks = Math.Min(consecutiveSeeks + 1, 10);
            stableListenSince = 0;
            inSync = false;
        }
        if (cmd is Command.Open or Command.Select) {
            ForceResyncPending = false;
            if (firstRequest == 0) firstRequest = now;
            if (cmd == Command.Select) { attempts++; selectionAt = now; }
            else selectionAt = 0;
        }
        if (cmd is Command.Seek or Command.Next or Command.Previous or Command.Start or Command.Open or Command.Select)
            ResetMotion();
    }

    public Decision Decide(Frame f, Track t, long now)
    {
        stallRecoveryPending = false;
        var changed = t.Id != seen || t.Album != album;
        if (changed) {
            seen = t.Id;
            album = t.Album;
            stallObserved = -1;
            stallSince = 0;
            ResetMotion();
        }
        bool moving = Moving(t, now);
        Decision quiet = new(Command.Quiet);
        Decision stop = new(t.Playing && (lastRequest == 0 || now - lastRequest >= 350) ? Command.Pause : Command.Quiet);
        bool cooled = lastRequest == 0 || now - lastRequest >= 650;

        if (!f.Fresh(now) || f.Role == Role.Waiting) {
            if (t.Playing && !manual && t.Id != 0) held = t.Id;
            active = false;
            DriftMs = 0;
            Health = f.Fresh(now) ? SyncState.Waiting : SyncState.Idle;
            ResetMotion();
            return stop;
        }

        if (f.Role is Role.Solo or Role.Host) {
            DriftMs = 0;
            if (!f.NeedsHost) {
                if (t.Playing && !manual && t.Id != 0) held = t.Id;
                active = false;
                Health = SyncState.Idle;
                ResetMotion();
                return stop;
            }
            if (NextPending && cooled && t.Id != 0) {
                Health = SyncState.Adjusting;
                return new(Command.Next);
            }
            if (PreviousPending && cooled && t.Id != 0) {
                Health = SyncState.Adjusting;
                return new(Command.Previous);
            }
            if (manual) {
                Health = SyncState.Idle;
                return stop;
            }
            if (!t.Playing) {
                if (active && !changed && held == 0) manual = true; // the host paused in the official player
                active = false;
                Health = held != 0 && held == t.Id ? SyncState.Adjusting : SyncState.Idle;
                return held != 0 && held == t.Id && cooled ? new(Command.Start) : quiet;
            }
            held = 0; active = true;
            if (!moving) {
                Health = SyncState.Buffering;
                return quiet;
            }
            Health = SyncState.Synced;
            return new(f.Seated ? Command.Listen : Command.Relay);
        }

        NextPending = false;
        PreviousPending = false;
        held = 0;
        active = manual = false;

        if (!f.HasProgram(now)) {
            DriftMs = 0;
            inSync = false;
            driftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            Health = SyncState.Waiting;
            ResetMotion();
            return stop;
        }

        if (target != f.Song || targetAlbum != f.Album) {
            ResetTarget();
            target = f.Song;
            targetAlbum = f.Album;
            cooled = true;
            moving = false;
        }

        if (!t.Matches(f)) {
            DriftMs = 0;
            inSync = false;
            driftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            if (!t.Ready) {
                Health = SyncState.Waiting;
                return quiet;
            }
            if (firstRequest != 0 && (now - firstRequest > MissingTimeoutMs || (attempts >= MaxSelectAttempts && now - selectionAt > 4000))) {
                Health = SyncState.Missing;
                return new(Command.Missing);
            }
            if (!t.PageMatches(f)) {
                Health = SyncState.Adjusting;
                return firstRequest == 0 || ForceResyncPending ? new(Command.Open) : quiet;
            }
            if (attempts >= MaxSelectAttempts || (selectionAt != 0 && now - selectionAt < 4500 && !ForceResyncPending)) {
                Health = SyncState.Adjusting;
                return quiet;
            }
            Health = SyncState.Adjusting;
            return new(Command.Select);
        }

        // Track matched (either via automation or user clicking Play manually): clear any Missing/Select state immediately.
        firstRequest = 0;
        selectionAt = 0;
        attempts = 0;

        if (t.Duration > 0 && Math.Abs(t.Duration - f.Length) > 850) {
            DriftMs = 0;
            Health = SyncState.Missing;
            return new(Command.Missing);
        }

        long desired = f.Target(now);
        if (desired >= f.Length - 400 || (t.Valid && t.Position >= t.Duration - 400 && desired >= f.Length - 700)) {
            DriftMs = 0;
            inSync = false;
            driftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            Health = SyncState.Waiting;
            return stop;
        }

        if (!t.Playing) {
            DriftMs = t.Valid ? (int)Math.Clamp(t.Position - desired, int.MinValue, int.MaxValue) : 0;
            driftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            Health = SyncState.Adjusting;
            return (cooled || awaitingStallRestart) ? new(Command.Start) : quiet;
        }

        if (!t.Valid) {
            DriftMs = 0;
            Health = SyncState.Buffering;
            return quiet;
        }

        long diff = t.Position - desired;
        DriftMs = (int)Math.Clamp(diff, int.MinValue, int.MaxValue);
        long absDrift = Math.Abs(diff);

        // Track Observed progress to detect buffering stalls even when Position is extrapolated.
        int actualObserved = t.Observed < 0 ? t.Position : t.Observed;
        if (stallSince == 0 || actualObserved != stallObserved) {
            stallObserved = actualObserved;
            stallSince = now;
        }

        if (!moving && stallSince > 0 && now - stallSince > StallTimeoutMs &&
            stallRecoveryAttempts < MaxStallRecoveries &&
            (lastStallRecoveryAt == 0 || now - lastStallRecoveryAt >= StallCooldownMs)) {
            Health = SyncState.Buffering;
            if (lastRequest == 0 || now - lastRequest >= 350) {
                stallRecoveryPending = true;
                return new(Command.Pause);
            }
            return quiet;
        }

        long seekBackoff = lastSeekAt == 0
            ? 0
            : Math.Min(MaxSeekBackoffMs, MinSeekBackoffMs + Math.Max(0, consecutiveSeeks - 1) * 500L);
        bool seekReady = ForceResyncPending
            ? (lastRequest == 0 || now - lastRequest >= 350)
            : (cooled && (lastSeekAt == 0 || now - lastSeekAt >= seekBackoff));

        if (!inSync || ForceResyncPending) {
            if (absDrift > InitialDriftThresholdMs) {
                stableListenSince = 0;
                Health = absDrift > HardDriftThresholdMs ? SyncState.Desynced : SyncState.Adjusting;
                return seekReady ? new(Command.Seek, desired) : quiet;
            }
            driftStreak = 0;
            if (!moving) {
                Health = SyncState.Buffering;
                return quiet;
            }
            inSync = true;
            ForceResyncPending = false;
            if (stableListenSince == 0) stableListenSince = now;
            if (now - stableListenSince >= 2000) consecutiveSeeks = 0;
            stallRecoveryAttempts = 0;
            Health = SyncState.Synced;
            return new(Command.Listen);
        }

        // Confirmed synced playback: hysteresis protects against choppy audio on minor network jitter.
        if (absDrift > HardDriftThresholdMs) {
            driftStreak++;
            stableListenSince = 0;
            Health = SyncState.Desynced;
            return seekReady ? new(Command.Seek, desired) : quiet;
        }

        if (absDrift > SoftDriftThresholdMs) {
            driftStreak++;
            if (driftStreak >= 2) {
                stableListenSince = 0;
                Health = SyncState.Adjusting;
                return seekReady ? new(Command.Seek, desired) : quiet;
            }
            Health = SyncState.Adjusting;
            return moving ? new(Command.Listen) : quiet;
        }

        // Within ±350 ms deadband (or hysteresis band <= 550 ms): do not seek.
        driftStreak = 0;
        if (!moving) {
            stableListenSince = 0;
            Health = SyncState.Buffering;
            return quiet;
        }
        if (stableListenSince == 0) stableListenSince = now;
        if (now - stableListenSince >= 2000) consecutiveSeeks = 0;
        stallRecoveryAttempts = 0;
        Health = absDrift <= DeadbandMs ? SyncState.Synced : SyncState.Adjusting;
        return new(Command.Listen);
    }
}
