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
    bool AuthRequired = false,
    bool DesktopBar = true)
{
    public static bool Ids(ulong id, ulong album) => id is > 0 and <= 999999999999 && album <= 999999999999;
    public bool Valid => Ids(Id, Album) && Reliable && Duration is >= 1000 and <= 86400000 && Position >= 0 && Position < Duration;
    public bool Matches(Frame f) => Id == f.Song && (f.Album == 0 || Album == f.Album);
    // A whole-second DOM clock may truncate a fractional MediaSession duration.
    // Same tolerance as clock() in controls.js; never substitutes for matching IDs.
    public bool DurationConflict(Frame f) => Duration > 0 && Math.Abs((long)Duration - f.Length) >= 1100;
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
    private const int ForceResyncThresholdMs = 220;
    private const int InitialDriftThresholdMs = 650;
    private const int DeadbandMs = 1000;
    private const int SoftDriftThresholdMs = 1800;
    private const int SoftDriftHoldMs = 2500;
    private const int HardDriftThresholdMs = 3500;
    private const int MinSeekBackoffMs = 6000;
    private const int MaxSeekBackoffMs = 15000;
    private const int SeekBackoffStepMs = 3000;
    private const int StableResetMs = 10000;
    private const int PostSeekGraceMs = 2500;
    private const int MotionWindowMs = 2400;
    private const int StallTimeoutMs = 6000;
    private const int StallCooldownMs = 7000;
    private const int MaxStallRecoveries = 2;
    private readonly GuestSelection selection = new();
    private bool browserPaused;
    private long switchingUntil;
    private ulong switchingFrom;
    private int skipFailures;
    private ulong skipSong, skipAlbum;
    public TuneIssue Issue => selection.Issue;

    private ulong seen, album, target, targetAlbum, held;
    private long anchor, lastMovement, lastRequest;
    private long lastSeekAt, postSeekGraceUntil, softDriftSince, stableListenSince, stallSince, lastStallRecoveryAt;
    private int position, hardDriftStreak, consecutiveSeeks, stallObserved = -1, stallRecoveryAttempts;
    private bool active, manual, inSync, stallRecoveryPending, awaitingStallRestart;

    public bool Paused => manual || browserPaused;
    public bool NextPending { get; private set; }
    public bool PreviousPending { get; private set; }
    public SyncState Health { get; private set; } = SyncState.Idle;
    public int DriftMs { get; private set; }
    public bool ForceResyncPending { get; private set; }

    private void QueueSkip(bool forward)
    {
        NextPending = forward;
        PreviousPending = !forward;
        skipFailures = 0;
        skipSong = seen;
        skipAlbum = album;
    }
    public void Next() => QueueSkip(true);
    public void Previous() => QueueSkip(false);
    public void CancelSkip() => NextPending = PreviousPending = false;

    public void Rejected(Command cmd, long now)
    {
        if (cmd is Command.Select or Command.Start) selection.Attempt(cmd, now, false);
        if (cmd is Command.Next or Command.Previous && ++skipFailures >= 3) NextPending = PreviousPending = false;
    }

    public void RequestResync()
    {
        ForceResyncPending = true;
        lastRequest = 0;
        lastSeekAt = 0;
        postSeekGraceUntil = 0;
        consecutiveSeeks = 0;
        softDriftSince = 0;
        hardDriftStreak = 0;
        selection.Restart();
        stallSince = 0;
        stallRecoveryAttempts = 0;
        stallRecoveryPending = false;
        awaitingStallRestart = false;
    }

    public void Toggle()
    {
        manual = !Paused;
        browserPaused = false;
        NextPending = PreviousPending = false;
        switchingUntil = 0;
        held = manual ? 0 : seen;
        lastRequest = 0;
    }

    public void PrepareHostNavigation()
    {
        Health = SyncState.Waiting;
        active = manual = browserPaused = false;
        NextPending = PreviousPending = false;
        switchingUntil = 0;
        held = 0;
        ResetMotion();
    }

    public void ResetTarget()
    {
        target = targetAlbum = 0;
        Health = SyncState.Waiting;
        DriftMs = 0;
        CancelSkip();
        selection.Reset();
        ForceResyncPending = false;
        lastRequest = 0;
        lastSeekAt = postSeekGraceUntil = softDriftSince = stableListenSince = 0;
        inSync = false;
        hardDriftStreak = 0;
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
        return lastMovement > 0 && now - lastMovement <= MotionWindowMs;
    }

    public void Sent(Command cmd, long now)
    {
        if (cmd == Command.Like) return;
        lastRequest = now;
        if (cmd is Command.Next or Command.Previous) {
            NextPending = PreviousPending = false;
            active = manual = browserPaused = false;
            switchingFrom = seen;
            switchingUntil = now + 1700;
            held = 0;
        }
        if (cmd == Command.Pause && stallRecoveryPending) {
            stallRecoveryPending = false;
            stallRecoveryAttempts++;
            lastStallRecoveryAt = now;
            stallSince = 0;
            stallObserved = -1;
            awaitingStallRestart = true;
            inSync = false;
            postSeekGraceUntil = 0;
            softDriftSince = 0;
            hardDriftStreak = 0;
            ForceResyncPending = true;
            ResetMotion();
        }
        if (cmd == Command.Start) {
            awaitingStallRestart = false;
        }
        bool keepSyncedSeek = false;
        if (cmd == Command.Seek) {
            bool wasInSync = inSync && !ForceResyncPending;
            keepSyncedSeek = wasInSync;
            ForceResyncPending = false;
            softDriftSince = 0;
            hardDriftStreak = 0;
            lastSeekAt = now;
            postSeekGraceUntil = now + PostSeekGraceMs;
            consecutiveSeeks = Math.Min(consecutiveSeeks + 1, 10);
            stableListenSince = 0;
            inSync = wasInSync;
        }
        if (cmd is Command.Open or Command.Select) ForceResyncPending = false;
        if (target != 0 && cmd is Command.Open or Command.Select or Command.Start) selection.Attempt(cmd, now, true);
        if ((cmd == Command.Seek && !keepSyncedSeek) ||
            cmd is Command.Next or Command.Previous or Command.Start or Command.Open or Command.Select)
            ResetMotion();
    }

    private Decision SelectGuest(Frame f, Track t, long now)
    {
        var command = selection.Decide(f, t, now);
        Health = command == Command.Missing ? SyncState.Missing : selection.Issue switch {
            TuneIssue.SignIn => SyncState.Waiting,
            TuneIssue.Timeline or TuneIssue.Duration => SyncState.Buffering,
            _ => SyncState.Adjusting
        };
        return new(command);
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
            if (target != 0) ResetTarget();
            NextPending = PreviousPending = false;
            if (t.Playing && !manual && t.Id != 0) held = t.Id;
            active = false;
            DriftMs = 0;
            Health = f.Fresh(now) ? SyncState.Waiting : SyncState.Idle;
            ResetMotion();
            return stop;
        }

        if (f.Role is Role.Solo or Role.Host) {
            DriftMs = 0;
            if (!f.NeedsHost || t.Id != skipSong || t.Album != skipAlbum) CancelSkip();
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
            // A transition may expose the previous ID and a short, synthetic pause.
            // Only the radio's explicit Pause command latches. A Play on the site
            // always recovers a web pause, including when the user picks a new song.
            if (now < switchingUntil && (t.Id == 0 || t.Id == switchingFrom)) {
                Health = SyncState.Adjusting;
                ResetMotion();
                return quiet;
            }
            switchingUntil = 0;
            if (changed) browserPaused = false;
            if (!t.Playing) {
                if (active && !changed && held == 0 && t.Id != 0) browserPaused = true;
                active = false;
                Health = held != 0 && held == t.Id ? SyncState.Adjusting : SyncState.Idle;
                return held != 0 && held == t.Id && cooled ? new(Command.Start) : quiet;
            }
            browserPaused = false;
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
        active = manual = browserPaused = false;

        if (!f.HasProgram(now)) {
            DriftMs = 0;
            if (target != 0) ResetTarget();
            Health = SyncState.Waiting;
            ResetMotion();
            return stop;
        }

        if (target != f.Song || targetAlbum != f.Album) {
            bool replacing = target != 0;
            ResetTarget();
            target = f.Song;
            targetAlbum = f.Album;
            selection.Begin(now, replacing);
            cooled = true;
            moving = false;
        }

        if (!t.Matches(f) || t.AuthRequired || t.DurationConflict(f)) {
            DriftMs = 0;
            if (inSync) {
                // Local manual skip or stale metadata: revoke immediately, but
                // don't let the previous song's seek backoff delay rejoining.
                selection.Begin(now, true);
                lastSeekAt = stableListenSince = 0;
                consecutiveSeeks = stallRecoveryAttempts = 0;
            }
            inSync = false;
            postSeekGraceUntil = softDriftSince = stallSince = 0;
            hardDriftStreak = 0;
            stallObserved = -1;
            ResetMotion();
            return SelectGuest(f, t, now);
        }

        long desired = f.Target(now);
        if (desired >= f.Length - 400 || (t.Valid && t.Position >= t.Duration - 400 && desired >= f.Length - 700)) {
            DriftMs = 0;
            inSync = false;
            postSeekGraceUntil = 0;
            softDriftSince = 0;
            hardDriftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            Health = SyncState.Waiting;
            return stop;
        }

        if (!t.Playing) {
            DriftMs = t.Valid ? (int)Math.Clamp(t.Position - desired, int.MinValue, int.MaxValue) : 0;
            softDriftSince = 0;
            hardDriftStreak = 0;
            stallSince = 0;
            stallObserved = -1;
            if (!cooled && !awaitingStallRestart) { Health = SyncState.Buffering; return quiet; }
            return SelectGuest(f, t, now);
        }

        if (!t.Valid) {
            DriftMs = 0;
            return SelectGuest(f, t, now);
        }

        // A real matching playback (including a manual click) wins even after a timeout.
        selection.Reset();
        long diff = t.Position - desired;
        DriftMs = (int)Math.Clamp(diff, int.MinValue, int.MaxValue);
        long absDrift = Math.Abs(diff);

        int rttMargin = Math.Clamp(f.Rtt, 0, 1000);
        int effectiveSoftMs = Math.Max(DeadbandMs, SoftDriftThresholdMs + rttMargin);
        int effectiveHardMs = Math.Max(HardDriftThresholdMs, effectiveSoftMs + 1500);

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
            : Math.Min(MaxSeekBackoffMs, MinSeekBackoffMs + Math.Max(0, consecutiveSeeks - 1) * (long)SeekBackoffStepMs);
        bool inPostSeekGrace = postSeekGraceUntil > 0 && now < postSeekGraceUntil;
        bool seekReady = ForceResyncPending
            ? (lastRequest == 0 || now - lastRequest >= 350)
            : (cooled && !inPostSeekGrace && (lastSeekAt == 0 || now - lastSeekAt >= seekBackoff));

        if (!inSync || ForceResyncPending) {
            int entryThreshold = ForceResyncPending ? ForceResyncThresholdMs : InitialDriftThresholdMs;
            if (absDrift > entryThreshold) {
                if (!ForceResyncPending && lastSeekAt > 0 && !inPostSeekGrace && absDrift <= effectiveSoftMs && moving) {
                    inSync = true;
                    softDriftSince = 0;
                    hardDriftStreak = 0;
                    if (stableListenSince == 0) stableListenSince = now;
                    stallRecoveryAttempts = 0;
                    Health = SyncState.Synced;
                    return new(Command.Listen);
                }
                stableListenSince = 0;
                Health = absDrift > effectiveHardMs ? SyncState.Desynced : SyncState.Adjusting;
                return seekReady ? new(Command.Seek, desired) : quiet;
            }
            softDriftSince = 0;
            hardDriftStreak = 0;
            if (!moving) {
                Health = SyncState.Buffering;
                return quiet;
            }
            inSync = true;
            ForceResyncPending = false;
            if (stableListenSince == 0) stableListenSince = now;
            if (now - stableListenSince >= StableResetMs) consecutiveSeeks = 0;
            stallRecoveryAttempts = 0;
            Health = SyncState.Synced;
            return new(Command.Listen);
        }

        // Confirmed synced playback: protect continuous audio across network jitter, backoff, grace, and brief slider pauses.
        SyncState driftHealth = absDrift > effectiveHardMs ? SyncState.Desynced
            : absDrift > effectiveSoftMs ? SyncState.Adjusting
            : SyncState.Synced;

        if (inPostSeekGrace) {
            softDriftSince = 0;
            hardDriftStreak = 0;
            stableListenSince = 0;
            Health = driftHealth;
            return new(Command.Listen);
        }

        if (absDrift > effectiveHardMs) {
            hardDriftStreak++;
            if (softDriftSince == 0) softDriftSince = now;
            stableListenSince = 0;
            Health = SyncState.Desynced;
            return hardDriftStreak >= 2 && seekReady ? new(Command.Seek, desired) : new(Command.Listen);
        }

        hardDriftStreak = 0;

        if (absDrift > effectiveSoftMs) {
            if (softDriftSince == 0) softDriftSince = now;
            stableListenSince = 0;
            Health = SyncState.Adjusting;
            return now - softDriftSince >= SoftDriftHoldMs && seekReady ? new(Command.Seek, desired) : new(Command.Listen);
        }

        // Within safe synced zone (<= effectiveSoftMs): never seek, keep audio flowing.
        softDriftSince = 0;
        if (!moving) {
            stableListenSince = 0;
            if (stallSince > 0 && now - stallSince > StallTimeoutMs) {
                Health = SyncState.Buffering;
                return quiet;
            }
            Health = SyncState.Synced;
            return new(Command.Listen);
        }
        if (stableListenSince == 0) stableListenSince = now;
        if (now - stableListenSince >= StableResetMs) consecutiveSeeks = 0;
        stallRecoveryAttempts = 0;
        Health = SyncState.Synced;
        return new(Command.Listen);
    }
}
