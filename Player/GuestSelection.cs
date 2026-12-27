namespace DirtRadio;

internal enum TuneIssue { None, SignIn, Page, Selection, Start, Duration, Timeline }

// One bounded transaction for the current station target, not a queue of URLs.
// The site may change the URL, the player bar and the clock on different ticks.
internal sealed class GuestSelection
{
    private const int TimeoutMs = 20000, SettleMs = 420, MaxAttempts = 3;
    private long since, settleUntil, openedAt, attemptedAt, durationMismatchSince;
    private int opens, attempts;
    private Command lastAction;
    private bool accepted, retry, matchedOnce;
    public TuneIssue Issue { get; private set; }

    public void Reset()
    {
        since = settleUntil = openedAt = attemptedAt = durationMismatchSince = 0;
        opens = attempts = 0;
        lastAction = Command.Quiet;
        accepted = retry = matchedOnce = false;
        Issue = TuneIssue.None;
    }

    public void Begin(long now, bool replacing)
    {
        Reset();
        settleUntil = replacing ? now + SettleMs : 0;
    }

    public void Restart()
    {
        Reset();
        retry = true;
    }

    public void Attempt(Command cmd, long now, bool sent)
    {
        if (since == 0) since = now;
        retry = false;
        if (cmd == Command.Open) {
            openedAt = now;
            ++opens;
            return;
        }
        if (cmd != lastAction) attempts = 0;
        ++attempts;
        lastAction = cmd;
        attemptedAt = now;
        accepted = sent;
    }

    public Command Decide(Frame f, Track t, long now)
    {
        if (t.AuthRequired) { Reset(); Issue = TuneIssue.SignIn; return Command.Quiet; }
        if (since == 0) since = now;
        bool exact = t.Matches(f);
        bool wrongLength = exact && t.DurationConflict(f);
        if (exact && !wrongLength && !matchedOnce) {
            // Even after an expired selection, a late user click may select the
            // right song in a paused state. Give that song one fresh start budget.
            since = now;
            matchedOnce = true;
        }
        Issue = !t.Ready ? TuneIssue.Page : wrongLength ? TuneIssue.Duration :
            !exact ? (t.PageMatches(f) ? TuneIssue.Selection : TuneIssue.Page) :
            !t.Playing ? TuneIssue.Start : TuneIssue.Timeline;
        if (now < settleUntil) return Command.Quiet;
        if (retry && (!exact || wrongLength || !t.Ready || (t.Playing && !t.Valid))) return Command.Open;
        if (now - since >= TimeoutMs) return Command.Missing;
        if (wrongLength) {
            // A stale clock paired with a fresh label is common during a skip.
            // Wait for the real duration instead of starting a different edit.
            if (durationMismatchSince == 0) durationMismatchSince = now;
            return now - durationMismatchSince < 2500 ? Command.Quiet : Command.Missing;
        }
        durationMismatchSince = 0;
        if (!t.Ready) return Command.Quiet;
        if (!exact && !t.PageMatches(f)) {
            // Redirect or navigation away from the target. Only retry once and
            // never reload on every poll; leave time for a manual Play gesture.
            if (opens == 0 || (opens == 1 && now - openedAt >= 4000)) return Command.Open;
            return Command.Quiet;
        }
        if (exact && t.Playing) return Command.Quiet;
        var action = exact ? Command.Start : Command.Select;
        if (action != lastAction) return action;
        long elapsed = now - attemptedAt;
        if (attempts >= MaxAttempts) return elapsed >= 4000 ? Command.Missing : Command.Quiet;
        // A dispatched DOM click is not evidence of playback. Give the official
        // player time to respond before trying again. Count rejected clicks too.
        return elapsed >= (!accepted ? 1800 : exact ? 2400 : 4500) ? action : Command.Quiet;
    }
}
