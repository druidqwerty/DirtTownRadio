using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DirtRadio;

internal static partial class Checks
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    private static int total;

    private static void Assert(bool b, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!b) throw new Exception("Check failed at line " + line);
        ++total;
    }

    internal static void Realize(Control c)
    {
        _ = c.Handle;
        foreach (Control child in c.Controls) Realize(child);
    }

    private static void VerifyNoOverlaps(Control container)
    {
        var children = container.Controls.Cast<Control>().ToArray();
        Assert(children.Length > 0);
        for (int i = 0; i < children.Length; ++i) {
            Assert(container.ClientRectangle.Contains(children[i].Bounds));
            for (int j = i + 1; j < children.Length; ++j) {
                Assert(!children[i].Bounds.IntersectsWith(children[j].Bounds));
            }
            if (children[i] is Panel) {
                VerifyNoOverlaps(children[i]);
            }
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        bool headless = args.Length == 1 && args[0] == "--headless";
        if (!headless) ApplicationConfiguration.Initialize();
        if (args.Length is 1 or 2 && args[0] is "--web-fixture" or "--radio-fixture") {
            WebFixture.Run(args[0] == "--radio-fixture", args.Length == 2 ? args[1] : null);
            return;
        }

        TestTuner();
        TestHostStation();
        TestGuestTuning();
        TestMixer();
        TestBridge();
        TestYandexAndTrack();
        TestRadioCore();
        TestLaunchOptionsAndSettings();
        TestDiagnosticsAndSanitizer();
        TestOverlayPosition();
        TestDriveControls();
        static void Check(bool result, string reason)
        {
            if (!result) throw new Exception(reason);
            ++total;
        }
        HotkeyChecks.Run(Check, headless);
        BookmarkChecks.Run(Check, headless);
        if (!headless) TestUiAndDialogs(args.Length == 1 ? args[0] : null);

        Console.WriteLine("PASS: " + total + " player checks, no media");
    }

    private static void TestTuner()
    {
        var tuner = new Tuner();
        var a = new Track(123, 48, 10000, 150000, true, "Title", Artist: "Artist");
        var b = a with { Id = 456 }; // identical text, different recording
        var f = new Frame(5000, Role.Guest, 7, 123, 10000, 150000, 120, 48);

        // Guest Open -> 3 Select attempts -> Missing -> instant recovery on match
        Assert(tuner.Decide(f, b, 5000).Command == Command.Open);
        tuner.Sent(Command.Open, 5000);
        Assert(tuner.Decide(f, b, 5100).Command == Command.Quiet);
        var page = b with { Page = 123, PageAlbum = 48 };
        Assert(tuner.Decide(f, page, 5120).Command == Command.Select);
        tuner.Sent(Command.Select, 5120);
        Assert(tuner.Decide(f, page, 5300).Command == Command.Quiet);
        // 2nd Select attempt after cooldown
        Assert(tuner.Decide(f with { Stamp = 9800, Position = 14800 }, page, 9800).Command == Command.Select);
        tuner.Sent(Command.Select, 9800);
        // 3rd Select attempt after cooldown
        Assert(tuner.Decide(f with { Stamp = 14500, Position = 19500 }, page, 14500).Command == Command.Select);
        tuner.Sent(Command.Select, 14500);
        // Still waiting immediately after 3rd Select
        Assert(tuner.Decide(f with { Stamp = 14800, Position = 19800 }, page, 14800).Command == Command.Quiet);
        // Missing after 3 failed Select attempts + wait > 4s (or > 20s overall)
        Assert(tuner.Decide(f with { Stamp = 19000, Position = 24000 }, page, 19000).Command == Command.Missing);
        Assert(tuner.Health == SyncState.Missing);

        // Instant recovery from Missing when user manually starts matching track
        var recoveredFrame = f with { Stamp = 19100, Position = 24100 };
        var recoveredTrack = a with { Position = 24100 };
        Assert(tuner.Decide(recoveredFrame, recoveredTrack, 19100).Command == Command.Quiet);
        Assert(tuner.Health != SyncState.Missing);
        Assert(tuner.Decide(recoveredFrame with { Stamp = 19220, Position = 24220 },
            recoveredTrack with { Position = 24220 }, 19220).Command == Command.Listen);
        Assert(tuner.Health == SyncState.Synced);

        // Album mismatch triggers Open, album=0 ignores album
        tuner.ResetTarget();
        Assert(tuner.Decide(f, a with { Album = 99 }, 5000).Command == Command.Open);
        Assert(tuner.Decide(f with { Album = 0 }, a, 5000).Command == Command.Quiet);

        // Frozen position cannot confirm playback, movement confirms Listen
        tuner.ResetTarget();
        Assert(tuner.Decide(f, a, 5000).Command == Command.Quiet);
        Assert(tuner.Decide(f, a, 5100).Command == Command.Quiet);
        Assert(tuner.Decide(f, a, 5200).Command == Command.Quiet);
        Assert(tuner.Decide(f, a with { Position = 10210 }, 5210).Command == Command.Listen);

        // Hysteresis once inSync: ±1000 ms deadband MUST NOT seek and stays Synced + Listen
        long now = 5400;
        int basePos = 10400;
        for (int delta = -990; delta <= 990; delta += 90) {
            now += 120;
            basePos += 120;
            var liveFrame = f with { Stamp = now, Position = basePos };
            var liveTrack = a with { Position = basePos + delta };
            var dec = tuner.Decide(liveFrame, liveTrack, now);
            Assert(dec.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }

        // Initial entry comfort threshold (650 ms): 500 ms enters Listen directly, 800 ms seeks
        var syncFrame = f with { Stamp = 10000, Position = 20000 };
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20500 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20620 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20740 }, 10240).Command == Command.Listen);
        Assert(tuner.Health == SyncState.Synced);
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20800 }, 10000) == new Decision(Command.Seek, 20000));

        // Scenario 1: Unstable connection with ±900..1500 ms jitter and a rare 2200 ms spike lasting 1.5 s -> 0 seeks, continuous Listen, Synced
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240 }, 10240).Command == Command.Listen);
        Assert(tuner.Health == SyncState.Synced);
        int[] jitterProfile = [-900, 1200, -1450, 1500, -1100, 1350, -1500, 950];
        long simNow = 10340;
        int simHost = 20340;
        int simObs = 20340;
        foreach (int jDelta in jitterProfile) {
            simNow += 120;
            simHost += 120;
            simObs += 120;
            var d = tuner.Decide(syncFrame with { Stamp = simNow, Position = simHost },
                a with { Position = simHost + jDelta, Observed = simObs }, simNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }
        // Rare 2200 ms spike lasting 1.5 s (< 2.5 s hold, <= effectiveHardMs 3500 ms) -> 0 seeks, continuous Listen
        for (int step = 0; step < 15; ++step) {
            simNow += 100;
            simHost += 100;
            simObs += 100;
            var d = tuner.Decide(syncFrame with { Stamp = simNow, Position = simHost },
                a with { Position = simHost + 2200, Observed = simObs }, simNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Adjusting);
        }
        // Back to ±900..1500 ms -> immediately Synced, still 0 seeks
        foreach (int jDelta in jitterProfile) {
            simNow += 120;
            simHost += 120;
            simObs += 120;
            var d = tuner.Decide(syncFrame with { Stamp = simNow, Position = simHost },
                a with { Position = simHost + jDelta, Observed = simObs }, simNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }

        // RTT adaptive margin: at RTT 600 ms (effectiveSoftMs = 2400 ms), 2200 ms drift for 4 s -> 0 seeks, Synced + Listen
        for (int step = 0; step < 40; ++step) {
            simNow += 100;
            simHost += 100;
            simObs += 100;
            var d = tuner.Decide(syncFrame with { Stamp = simNow, Position = simHost, Rtt = 600 },
                a with { Position = simHost + 2200, Observed = simObs }, simNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }

        // Scenario 2: Sustained 2100 ms drift for >= 2.5 s (Rtt = 120 -> effectiveSoftMs = 1920 ms) -> exactly 1 Seek, then grace + 6 s backoff with continuous Listen
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240 }, 10240).Command == Command.Listen);
        int softSeeks = 0;
        long softSeekAt = 0;
        long softNow = 10340;
        int softHost = 20340;
        for (int step = 0; step < 26; ++step) {
            softNow += 100;
            softHost += 100;
            var d = tuner.Decide(syncFrame with { Stamp = softNow, Position = softHost },
                a with { Position = softHost - 2100, Observed = softHost - 2100 }, softNow);
            if (d.Command == Command.Seek) {
                Assert(step == 25); // 2500 ms elapsed since first soft drift tick (step 0)
                Assert(d.Target == softHost);
                softSeeks++;
                softSeekAt = softNow;
                tuner.Sent(Command.Seek, softNow);
            } else {
                Assert(d.Command == Command.Listen && tuner.Health == SyncState.Adjusting);
            }
        }
        Assert(softSeeks == 1);
        // PostSeekGraceMs (2500 ms) + remaining MinSeekBackoffMs (total 6000 ms): continuous Listen, no Quiet, no fallback to strict 650 ms threshold
        for (int step = 0; step < 58; ++step) {
            softNow += 100;
            softHost += 100;
            // First 25 ticks still show old 2100 ms drift (settling); next 33 ticks settle at 800 ms (> 650 ms initial, <= 1000 ms deadband)
            int delta = step < 25 ? -2100 : -800;
            var d = tuner.Decide(syncFrame with { Stamp = softNow, Position = softHost },
                a with { Position = softHost + delta, Observed = softHost + delta }, softNow);
            Assert(d.Command == Command.Listen);
            if (step >= 25) Assert(tuner.Health == SyncState.Synced);
        }
        Assert(softNow - softSeekAt < 6000);
        // Even after backoff expires, staying at 800 ms drift proves inSync was NOT lost -> still Listen + Synced, no Seek!
        for (int step = 0; step < 15; ++step) {
            softNow += 100;
            softHost += 100;
            var d = tuner.Decide(syncFrame with { Stamp = softNow, Position = softHost },
                a with { Position = softHost - 800, Observed = softHost - 800 }, softNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }

        // Backoff progression: 6 s after 1st seek -> 9 s after 2nd seek (+3 s step), reset to 6 s after 10 s stable listening
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240 }, 10240).Command == Command.Listen);
        // 1st hard seek at 11100
        Assert(tuner.Decide(syncFrame with { Stamp = 11000, Position = 30000 }, a with { Position = 21000 }, 11000).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = 11100, Position = 30100 }, a with { Position = 21100 }, 11100) == new Decision(Command.Seek, 30100));
        tuner.Sent(Command.Seek, 11100);
        // At +5900 ms (17000): still inside 6000 ms backoff -> Listen, no Seek
        Assert(tuner.Decide(syncFrame with { Stamp = 16900, Position = 35900 }, a with { Position = 26900 }, 16900).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = 17000, Position = 36000 }, a with { Position = 27000 }, 17000).Command == Command.Listen);
        // At +6000 ms (17100): 2nd seek allowed
        Assert(tuner.Decide(syncFrame with { Stamp = 17100, Position = 36100 }, a with { Position = 27100 }, 17100) == new Decision(Command.Seek, 36100));
        tuner.Sent(Command.Seek, 17100);
        // At +8900 ms (26000): still inside escalated 9000 ms backoff -> Listen, no Seek
        Assert(tuner.Decide(syncFrame with { Stamp = 25900, Position = 44900 }, a with { Position = 35900 }, 25900).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = 26000, Position = 45000 }, a with { Position = 36000 }, 26000).Command == Command.Listen);
        // At +9000 ms (26100): 3rd seek allowed
        Assert(tuner.Decide(syncFrame with { Stamp = 26100, Position = 45100 }, a with { Position = 36100 }, 26100) == new Decision(Command.Seek, 45100));
        tuner.Sent(Command.Seek, 26100);
        // Stable listening for > 10 s after PostSeekGraceMs (28600..39200) resets consecutiveSeeks back to 0 -> next seek has 6 s backoff again
        long stabNow = 28600;
        int stabPos = 47600;
        for (int step = 0; step < 55; ++step) {
            stabNow += 200;
            stabPos += 200;
            var d = tuner.Decide(syncFrame with { Stamp = stabNow, Position = stabPos },
                a with { Position = stabPos, Observed = stabPos }, stabNow);
            Assert(d.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }
        // Trigger seek #4 after reset -> backoff must be 6000 ms (not 12000 ms)
        stabNow += 100; stabPos += 100;
        Assert(tuner.Decide(syncFrame with { Stamp = stabNow, Position = stabPos + 15000 }, a with { Position = stabPos }, stabNow).Command == Command.Listen);
        stabNow += 100; stabPos += 100;
        Assert(tuner.Decide(syncFrame with { Stamp = stabNow, Position = stabPos + 15000 }, a with { Position = stabPos }, stabNow) == new Decision(Command.Seek, stabPos + 15000));
        tuner.Sent(Command.Seek, stabNow);
        long seek4At = stabNow;
        Assert(tuner.Decide(syncFrame with { Stamp = seek4At + 5900, Position = stabPos + 20900 }, a with { Position = stabPos + 5900 }, seek4At + 5900).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = seek4At + 6000, Position = stabPos + 21000 }, a with { Position = stabPos + 6000 }, seek4At + 6000) == new Decision(Command.Seek, stabPos + 21000));

        // Scenario 3: Explicit host seek (+15 s) -> corrupt single tick ignored, 2 consecutive ticks Seek fast (< 0.5 s), then smooth Listen
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240 }, 10240).Command == Command.Listen);
        // Single corrupt frame (+15 s) -> must NOT seek on 1st tick and must stay Listen
        var corruptTick = tuner.Decide(syncFrame with { Stamp = 12000, Position = 37000 }, a with { Position = 22000 }, 12000);
        Assert(corruptTick.Command == Command.Listen && tuner.Health == SyncState.Desynced);
        var backNormal = tuner.Decide(syncFrame with { Stamp = 12100, Position = 22100 }, a with { Position = 22100 }, 12100);
        Assert(backNormal.Command == Command.Listen && tuner.Health == SyncState.Synced);
        // Real host +15 s jump across 2 consecutive ticks -> Seek on 2nd tick (100 ms later)
        var hard1 = tuner.Decide(syncFrame with { Stamp = 13000, Position = 38000 }, a with { Position = 23000 }, 13000);
        Assert(hard1.Command == Command.Listen && tuner.Health == SyncState.Desynced);
        var hard2 = tuner.Decide(syncFrame with { Stamp = 13100, Position = 38100 }, a with { Position = 23100 }, 13100);
        Assert(hard2 == new Decision(Command.Seek, 38100));
        tuner.Sent(Command.Seek, 13100);
        // Smooth continuation during post-seek settling even when Observed jumps to 38200 (temporary !moving)
        Assert(tuner.Decide(syncFrame with { Stamp = 13200, Position = 38200 },
            a with { Position = 38200, Observed = 38200 }, 13200).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = 13320, Position = 38320 },
            a with { Position = 38320, Observed = 38320 }, 13320).Command == Command.Listen);
        Assert(tuner.Health == SyncState.Synced);

        // Scenario 4: Observed tick delay of 1600 ms -> Moving stays true (window 2400 ms), no false Buffering or pauses on Host or Guest
        tuner = new Tuner();
        var hostFrame = f with { Role = Role.Host, Flags = 4, Song = 0, Album = 0 };
        Assert(tuner.Decide(hostFrame with { Stamp = 5000 }, a with { Position = 10000, Observed = 10000 }, 5000).Command == Command.Quiet);
        Assert(tuner.Decide(hostFrame with { Stamp = 5100 }, a with { Position = 10100, Observed = 10100 }, 5100).Command == Command.Listen);
        for (int ms = 100; ms <= 1600; ms += 100) {
            var hd = tuner.Decide(hostFrame with { Stamp = 5100 + ms },
                a with { Position = 10100 + ms, Observed = 10100 }, 5100 + ms);
            Assert(hd.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }
        // Observed advances at +1700 ms -> still smoothly synced
        Assert(tuner.Decide(hostFrame with { Stamp = 6800 },
            a with { Position = 11800, Observed = 11800 }, 6800).Command == Command.Listen);
        // True freeze > 2400 ms on Host -> honest Buffering detection still fires
        Assert(tuner.Decide(hostFrame with { Stamp = 9300 },
            a with { Position = 11800, Observed = 11800 }, 9300).Command == Command.Quiet);
        Assert(tuner.Health == SyncState.Buffering);
        // Guest with 1600 ms Observed delay -> stays Listen + Synced
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000, Observed = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120, Observed = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240, Observed = 20240 }, 10240).Command == Command.Listen);
        for (int ms = 100; ms <= 1600; ms += 100) {
            var gd = tuner.Decide(syncFrame with { Stamp = 10240 + ms, Position = 20240 + ms },
                a with { Position = 20240 + ms, Observed = 20240 }, 10240 + ms);
            Assert(gd.Command == Command.Listen && tuner.Health == SyncState.Synced);
        }

        // RequestResync() forces immediate Seek at 260 ms (inside normal ±1000 ms deadband!)
        tuner = new Tuner();
        Assert(tuner.Decide(syncFrame, a with { Position = 20000 }, 10000).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10120, Position = 20120 }, a with { Position = 20120 }, 10120).Command == Command.Quiet);
        Assert(tuner.Decide(syncFrame with { Stamp = 10240, Position = 20240 }, a with { Position = 20240 }, 10240).Command == Command.Listen);
        Assert(tuner.Decide(syncFrame with { Stamp = 10360, Position = 20360 }, a with { Position = 20620 }, 10360).Command == Command.Listen);
        tuner.RequestResync();
        Assert(tuner.ForceResyncPending);
        var forced = tuner.Decide(syncFrame with { Stamp = 10480, Position = 20480 }, a with { Position = 20740 }, 10480);
        Assert(forced == new Decision(Command.Seek, 20480));
        tuner.Sent(Command.Seek, 10480);
        Assert(!tuner.ForceResyncPending);

        // Buffering stall recovery: matching & Playing=true with frozen Observed > 6000 ms emits Pause (capped at 2)
        tuner = new Tuner();
        int pauseRecoveries = 0;
        long stallT = 20000;
        for (int step = 0; step < 60; ++step) {
            stallT += 400;
            var sf = f with { Stamp = stallT, Position = 30000 };
            var st = a with { Position = 30000, Observed = 30000, Playing = true };
            var sd = tuner.Decide(sf, st, stallT);
            if (sd.Command == Command.Pause) {
                ++pauseRecoveries;
                tuner.Sent(Command.Pause, stallT);
                // Simulate resume cycle
                stallT += 700;
                var resumeD = tuner.Decide(f with { Stamp = stallT, Position = 30000 },
                    st with { Playing = false }, stallT);
                Assert(resumeD.Command == Command.Start);
                tuner.Sent(Command.Start, stallT);
            }
        }
        Assert(pauseRecoveries == 2);

        // Stale frame / flags / end-of-track / duration mismatch checks
        tuner.ResetTarget();
        Assert(tuner.Decide(f, a, 6500).Command == Command.Pause);
        tuner.ResetTarget();
        Assert(tuner.Decide(f with { Flags = 3 }, a, 5100).Command == Command.Pause);
        Assert(tuner.Decide(f with { Flags = 5 }, a, 5100).Command == Command.Pause);
        Assert(tuner.Decide(f with { Song = 0 }, a, 5100).Command == Command.Pause);
        Assert(tuner.Decide(f with { Role = Role.Waiting }, a, 5100).Command == Command.Pause);
        Assert(tuner.Decide(f with { Position = 149999 }, a, 5100).Command == Command.Pause);
        Assert(tuner.Decide(f, a with { Duration = 160000 }, 5220).Command == Command.Quiet && tuner.Issue == TuneIssue.Duration);
        Assert(tuner.Decide(f, a with { Reliable = false }, 5220).Command == Command.Quiet);
        Assert(tuner.Decide(f, a with { Playing = false }, 5220).Command == Command.Start);

        // Host mode: Listen, Pause, Toggle, Relay, Next, Previous, Command.Like defined
        Assert(Enum.IsDefined(Command.Previous));
        Assert(Enum.IsDefined(Command.Like));
        var h = f with { Role = Role.Host, Flags = 4, Song = 0, Album = 0 };
        tuner = new Tuner();
        Assert(tuner.Decide(h, a, 5000).Command == Command.Quiet);
        Assert(tuner.Decide(h, a with { Position = 10100 }, 5100).Command == Command.Listen);
        Assert(tuner.Decide(h, a with { Playing = false }, 5140).Command == Command.Quiet && tuner.Paused);
        tuner.Decide(default, a, 5200);
        tuner.ResetTarget();
        Assert(tuner.Paused);
        tuner.Toggle();
        Assert(tuner.Decide(h, a with { Playing = false }, 5200).Command == Command.Start);
        Assert(tuner.Decide(h with { Flags = 0 }, a, 5300).Command == Command.Pause);
        Assert(tuner.Decide(h with { Flags = 8 }, a with { Playing = false }, 5350).Command == Command.Start);
        tuner.Decide(h with { Flags = 8 }, a, 5400);
        Assert(tuner.Decide(h with { Flags = 8 }, a with { Position = 10100 }, 5500).Command == Command.Relay);
        Assert(tuner.Decide(h with { Flags = 8, Role = Role.Solo }, a, 5520).Command == Command.Pause);
        tuner.Sent(Command.Start, 5520);
        tuner.Next();
        Assert(tuner.Decide(h, a, 5530).Command != Command.Next && tuner.NextPending);
        Assert(tuner.Decide(h with { Stamp = 6300 }, a, 6300).Command == Command.Next);
        tuner.Sent(Command.Next, 6300);
        Assert(!tuner.NextPending);

        // Host Previous
        tuner.Previous();
        Assert(tuner.PreviousPending);
        Assert(tuner.Decide(h with { Stamp = 6350 }, a, 6350).Command != Command.Previous);
        Assert(tuner.Decide(h with { Stamp = 7100 }, a, 7100).Command == Command.Previous);
        tuner.Sent(Command.Previous, 7100);
        Assert(!tuner.PreviousPending);

        // Host PrepareHostNavigation() resets manual pause and prevents false manual pause during navigation
        tuner.Toggle();
        Assert(tuner.Paused);
        tuner.PrepareHostNavigation();
        Assert(!tuner.Paused);
        Assert(tuner.Decide(h with { Stamp = 7200 }, a with { Playing = false }, 7200).Command == Command.Quiet);
        Assert(!tuner.Paused);

        // Resume from Waiting
        tuner = new Tuner();
        tuner.Decide(h with { Role = Role.Waiting }, a, 5000);
        Assert(tuner.Decide(h, a with { Playing = false }, 5100).Command == Command.Start);

        // Extrapolated position with frozen Observed must not confirm Listen
        tuner = new Tuner();
        for (int i = 0; i < 5; ++i) {
            var predicted = a with { Observed = 10000, Position = 10000 + 100 * i };
            Assert(tuner.Decide(f, predicted, 5000 + i * 100).Command != Command.Listen);
        }
        Assert(tuner.Decide(f, a with { Reliable = false, Playing = false, Duration = 0 }, 5500).Command == Command.Start);

        // Multi-car relay scenario
        var hostOnFoot = new Frame(20000, Role.Host, 8, 0, 0, 0, 0, 0, SeatedListeners: 1, ConnectedPeers: 2, AdapterVersion: 0x00030000u);
        var hostTrack = new Track(901, 77, 30000, 180000, true, "MultiCar", Artist: "Road");
        var hostTuner = new Tuner();
        var hostGate = new Mixer();
        Assert(hostOnFoot.NeedsHost && !hostOnFoot.Seated && hostOnFoot.Listeners);
        Assert(hostTuner.Decide(hostOnFoot, hostTrack, 20000).Command == Command.Quiet);
        Assert(hostTuner.Decide(hostOnFoot, hostTrack with { Position = 30120 }, 20120).Command == Command.Relay);
        hostGate.Grant(101, 1, hostOnFoot, hostTrack with { Position = 30120 }, 40, 20120);
        Assert(!hostGate.CanHear(101, 1, hostOnFoot, 20150, 40, true, false, false));

        var guest2Frame = new Frame(20120, Role.Guest, 7, 901, 30120, 180000, 45, 77);
        var guest2Tuner = new Tuner();
        var guest2Gate = new Mixer();
        Assert(guest2Tuner.Decide(guest2Frame, hostTrack with { Position = 30120 }, 20120).Command == Command.Quiet);
        Assert(guest2Tuner.Decide(guest2Frame, hostTrack with { Position = 30220 }, 20220).Command == Command.Quiet);
        Assert(guest2Tuner.Decide(guest2Frame, hostTrack with { Position = 30320 }, 20320).Command == Command.Listen);
        guest2Gate.Grant(202, 1, guest2Frame, hostTrack with { Position = 30320 }, 40, 20320);
        Assert(guest2Gate.CanHear(202, 1, guest2Frame, 20360, 40, true, false, false));
        Assert(!guest2Gate.CanHear(202, 1, guest2Frame with { Flags = 3 }, 20360, 40, true, false, false));
        Assert(hostTuner.Decide(hostOnFoot with { Flags = 0, Stamp = 20300, SeatedListeners = 0 }, hostTrack with { Position = 30300 }, 20300).Command == Command.Pause);

        // 300-track stress loop (1200 assertions)
        for (int i = 0; i < 300; ++i) {
            var id = (ulong)i + 5000;
            var sync = f with { Song = id, Stamp = 10000 + i * 5000, Position = 1000 + i };
            var local = a with { Id = id, Position = sync.Position };
            tuner = new Tuner();
            for (int j = 0; j < 3; ++j) {
                int elapsed = j * (75 + i % 81);
                var cmd = tuner.Decide(sync, local with { Position = local.Position + elapsed }, sync.Stamp + elapsed).Command;
                Assert(cmd == (j == 2 ? Command.Listen : Command.Quiet));
            }
            Assert(tuner.Decide(sync, local, sync.Stamp + 601).Command == Command.Pause);
        }
    }

    private static void TestMixer()
    {
        var a = new Track(123, 48, 10000, 150000, true, "Title");
        var f = new Frame(5000, Role.Guest, 7, 123, 10000, 150000, 120, 48);
        var gate = new Mixer();
        gate.Grant(76, 1, f, a, 35, 5100);
        Assert(gate.CanHear(76, 1, f, 5200, 35, true, false, false));
        Assert(!gate.CanHear(77, 1, f, 5200, 35, true, false, false));
        Assert(!gate.CanHear(76, 2, f, 5200, 35, true, false, false));
        Assert(!gate.CanHear(76, 1, f, 5200, 45, true, false, false));
        Assert(!gate.CanHear(76, 1, f, 5200, 35, false, false, false));
        Assert(!gate.CanHear(76, 1, f, 5200, 35, true, true, false));
        Assert(!gate.CanHear(76, 1, f, 5200, 35, true, false, true));
        Assert(!gate.CanHear(76, 1, f, 5500, 35, true, false, false));
        foreach (var wrong in new[] { f with { Flags = 3 }, f with { Song = 456 }, f with { Album = 9 }, f with { Role = Role.Host }, f with { Flags = 4 }, default(Frame) })
            Assert(!gate.CanHear(76, 1, wrong, 5200, 35, true, false, false));
        gate.Revoke();
        Assert(!gate.CanHear(76, 1, f, 5200, 35, true, false, false));
        gate.Grant(76, 1, f, a with { Level = false }, 35, 5100);
        Assert(!gate.CanHear(76, 1, f, 5200, 35, true, false, false));

        // Seamless Mixer.UpdateVolume without revoking sound
        gate.Grant(76, 1, f, a, 35, 5100);
        for (int vol = 5; vol <= 100; vol += 5) {
            gate.UpdateVolume(vol);
            Assert(gate.CanHear(76, 1, f, 5200, vol, true, false, false));
        }
        Assert(!gate.CanHear(76, 1, f, 5200, 50, true, false, false));
        // Instant revoke at 0 / out-of-range / muted / paused
        gate.UpdateVolume(0);
        Assert(!gate.CanHear(76, 1, f, 5200, 0, true, false, false));
        gate.Grant(76, 1, f, a, 40, 5100);
        Assert(!gate.CanHear(76, 1, f, 5200, 40, true, true, false));
        Assert(!gate.CanHear(76, 1, f, 5200, 40, true, false, true));
        gate.UpdateVolume(-1);
        Assert(!gate.CanHear(76, 1, f, 5200, 40, true, false, false));
        gate.Grant(76, 1, f, a, 40, 5100);
        gate.UpdateVolume(101);
        Assert(!gate.CanHear(76, 1, f, 5200, 40, true, false, false));

        // Mixer.Extend keeps audio alive across in-track seek when all safety checks hold, rejects exit/mismatch/pause
        gate.Grant(76, 1, f, a, 40, 5100);
        Assert(gate.Extend(76, 1, f with { Stamp = 5250 }, a with { Level = false }, 40, 5250));
        Assert(gate.CanHear(76, 1, f with { Stamp = 5250 }, 5450, 40, true, false, false));
        Assert(!gate.Extend(76, 1, f with { Stamp = 5300, Flags = 3 }, a, 40, 5300)); // exited vehicle
        Assert(!gate.Extend(76, 1, f with { Stamp = 5300 }, a with { Id = 999 }, 40, 5300)); // wrong track
        Assert(!gate.Extend(76, 1, f with { Stamp = 5300 }, a with { Playing = false }, 40, 5300)); // paused track
    }

    private static void TestBridge()
    {
        var a = new Track(123, 48, 10000, 150000, true, "Title");
        var f = new Frame(5000, Role.Guest, 7, 123, 10000, 150000, 120, 48, 2, 3, 0x00030000u);
        using var memory = MemoryMappedFile.CreateNew(null, 128);
        using var v = memory.CreateViewAccessor();
        int serial = 0;
        Bridge.Publish(v, ref serial, 1111, Role.Host, a);
        Assert(v.ReadUInt32(68) == 0x32525444 && v.ReadUInt64(80) == 123 && v.ReadUInt64(112) == 48 && v.ReadUInt32(100) == 1);
        Assert(v.ReadUInt32(96) == 3 && v.ReadInt32(88) == 10000 && v.ReadInt32(92) == 150000 && v.ReadInt64(72) == 1111);
        Bridge.Publish(v, ref serial, 1111, Role.Guest, a);
        Assert(v.ReadUInt64(80) == 0 && v.ReadUInt64(112) == 0 && v.ReadUInt32(96) == 1);

        // A restarted writer must not reuse its predecessor's sequence or publish an auth prompt.
        foreach (int previous in new[] { 2, 3, int.MaxValue - 1, int.MaxValue, -2 }) {
            serial = 0;
            v.Write(64, previous);
            Bridge.Publish(v, ref serial, 1112, Role.Host, a with { AuthRequired = true });
            Assert(v.ReadInt32(64) == unchecked((previous & ~1) + 2));
            Assert(v.ReadUInt64(80) == 0 && v.ReadUInt64(112) == 0 && v.ReadUInt32(96) == 1);
        }

        // Snapshot with v0.3.0 SeatedListeners, ConnectedPeers, AdapterVersion
        v.Write(0, 2);
        v.Write(4, Bridge.Magic);
        v.Write(8, 5000L);
        v.Write(16, 123UL);
        v.Write(24, 10000);
        v.Write(28, 150000);
        v.Write(32, 7);
        v.Write(36, 2);
        v.Write(40, 120);
        v.Write(44, (uint)(2 | (3 << 8)));
        v.Write(48, 48UL);
        v.Write(56, 0x00030000u);
        var snap = Bridge.Snapshot(v);
        Assert(snap == f);
        Assert(snap.SeatedListeners == 2 && snap.ConnectedPeers == 3 && snap.AdapterVersion == 0x00030000u);

        // Multiple packed listener/peer & adapter version values
        foreach (var (seated, peers, ver) in new[] { (0, 0, 0u), (1, 1, 0x00020000u), (4, 7, 0x00030000u), (12, 16, 0x00030100u) }) {
            v.Write(44, (uint)(seated | (peers << 8)));
            v.Write(56, ver);
            var s = Bridge.Snapshot(v);
            Assert(s.SeatedListeners == seated && s.ConnectedPeers == peers && s.AdapterVersion == ver);
        }

        // Torn sequence and invalid magic
        v.Write(0, 3);
        Assert(Bridge.Snapshot(v) == default);
        v.Write(0, 4);
        v.Write(4, 0x31525444);
        Assert(Bridge.Snapshot(v) == default);
    }

    private static void TestYandexAndTrack()
    {
        Assert(Yandex.Page(123, 48) == "https://music.yandex.ru/album/48/track/123");
        Assert(Yandex.Page(123, 0) == "https://music.yandex.ru/track/123");
        Assert(!Yandex.Allowed("https://music.yandex.ru.example.org/track/123") && !Yandex.Allowed("https://x@music.yandex.ru"));
        Assert(!Yandex.Music("https://passport.yandex.ru/") && !Yandex.Allowed("javascript:alert(1)") && !Yandex.Allowed("file:///a"));
        Assert(!Track.Ids(0, 1) && !Track.Ids(1, ulong.MaxValue) && !Track.Ids(1000000000000, 2));

        var withArtist = new Track(1, 2, 0, 10000, true, "Track", Artist: "Singer");
        Assert(withArtist.DisplayTitle.Contains("Singer") && withArtist.DisplayTitle.Contains("Track"));
        var titleOnly = new Track(1, 2, 0, 10000, true, "OnlyTitle");
        Assert(titleOnly.DisplayTitle == "OnlyTitle");
        var emptyTitle = new Track(1, 2, 0, 10000, true, "");
        Assert(emptyTitle.DisplayTitle == "Яндекс Музыка");
    }

    private static void TestRadioCore()
    {
        var cfg = new RadioSettings { Volume = 60, DuckPercent = 20, MuteWhenUnfocused = true };
        var radio = new Radio(0, cfg);
        Assert(radio.Volume == 60 && !radio.Enabled && !radio.Muted && !radio.Ducked && !radio.AuthChecked);
        radio.Volume = -1;
        Assert(radio.Volume == 0);
        radio.Volume = 120;
        Assert(radio.Volume == 100);
        radio.GameFocused = true;
        Assert(radio.EffectiveVolume == 100);
        radio.ToggleDuck();
        Assert(radio.Ducked && radio.EffectiveVolume == 20);
        radio.ToggleDuck();
        Assert(!radio.Ducked && radio.EffectiveVolume == 100);
        radio.GameFocused = false;
        Assert(radio.EffectiveVolume == 0);
        radio.GameFocused = true;
        radio.Mute();
        Assert(radio.Muted && radio.EffectiveVolume == 0);
        radio.Arm();
        Assert(!radio.Enabled);
        radio.Like();
        radio.Previous();
        radio.ResyncNow();
        var diag = radio.GetDiagnostics();
        Assert(diag.Checks.Count == 6 && !string.IsNullOrWhiteSpace(diag.Summary) && !string.IsNullOrWhiteSpace(diag.Hint));
        Assert(radio.History != null && radio.Log != null);

        // Require the matching adapter for this release; the v2 transport format remains unchanged.
        typeof(Radio).GetProperty(nameof(Radio.HasFreshFrame))!.SetValue(radio, true);
        typeof(Radio).GetProperty(nameof(Radio.AdapterVersion))!.SetValue(radio, 0x00030000u);
        Assert(radio.AdapterOutdated);
        typeof(Radio).GetProperty(nameof(Radio.AdapterVersion))!.SetValue(radio, 0x00040000u);
        Assert(radio.AdapterOutdated);
        typeof(Radio).GetProperty(nameof(Radio.AdapterVersion))!.SetValue(radio, 0x00050000u);
        var adapterCheck = radio.GetDiagnostics().Checks.Single(c => c.Name == "Адаптер WINMM.dll");
        Assert(!radio.AdapterOutdated && adapterCheck.Level == DiagLevel.Ok);
        Assert(adapterCheck.Detail.Contains("v0.5.0") && !adapterCheck.Detail.Contains("v5.0.0"));
        typeof(Radio).GetProperty(nameof(Radio.AdapterVersion))!.SetValue(radio, 0x00020000u);
        Assert(radio.AdapterOutdated);
        Assert(radio.GetDiagnostics().Checks.Single(c => c.Name == "Адаптер WINMM.dll").Level == DiagLevel.Warn);

        var selected = new Track(111, 222, 0, 9000, true, "Fixture");
        Assert(Radio.CanLike((111, 222), selected));
        Assert(!Radio.CanLike((111, 222), selected with { Id = 333 }));
        Assert(!Radio.CanLike((111, 222), selected with { Album = 444 }));
        Assert(!Radio.CanLike((111, 222), selected with { AuthRequired = true }));
        var hostRadio = new Radio(12345);
        Assert(!hostRadio.Enabled && !hostRadio.AuthChecked);
    }

    private static void TestLaunchOptionsAndSettings()
    {
        // LaunchOptions.Parse checks
        Assert(LaunchOptions.Parse([]) == new LaunchOptions(false, 0));
        Assert(LaunchOptions.Parse(["--autostart", "--pid", "12345"]) == new LaunchOptions(true, 12345));
        Assert(LaunchOptions.Parse(["--AUTOSTART", "--PID", "777"]) == new LaunchOptions(true, 777));
        Assert(LaunchOptions.Parse(["--pid", "-5"]) == new LaunchOptions(false, 0));
        Assert(LaunchOptions.Parse(["--pid", "0"]) == new LaunchOptions(false, 0));
        Assert(LaunchOptions.Parse(["--pid", "abc"]) == new LaunchOptions(false, 0));
        Assert(LaunchOptions.Parse(["--autostart", "--pid"]) == new LaunchOptions(true, 0));
        Assert(LaunchOptions.Parse(["--extra", "x", "--pid", "4242", "--autostart", "--other"]) == new LaunchOptions(true, 4242));
        Assert(LaunchOptions.Parse(["--pid", "--autostart"]) == new LaunchOptions(true, 0));

        // HotkeyBinding.IsSafeForGame() & Format()
        var emptyBind = default(HotkeyBinding);
        Assert(emptyBind.IsEmpty && emptyBind.IsSafeForGame() && emptyBind.Format() == "Не назначено");

        // Unsafe bare game keys
        foreach (int vk in new int[] { 'W', 'A', 'S', 'D', 'M', 'E', 'F', 'R', 'Q', 'P', 'L', 0x20, 0x09, 0x0D, 0x1B, '1', '2', '3', 0x26, 0x28 }) {
            Assert(!new HotkeyBinding(false, false, false, vk).IsSafeForGame());
        }
        // Pure modifiers cannot be main key even with modifier flags
        foreach (int modVk in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 }) {
            Assert(!new HotkeyBinding(true, false, false, modVk).IsSafeForGame());
        }
        // Safe modified keys
        Assert(new HotkeyBinding(true, false, false, 'M').IsSafeForGame());
        Assert(new HotkeyBinding(true, false, true, 'L').IsSafeForGame());
        Assert(new HotkeyBinding(true, false, true, 'R').IsSafeForGame());
        Assert(new HotkeyBinding(false, true, false, 'P').IsSafeForGame());
        Assert(new HotkeyBinding(true, false, false, 38).Format().Contains("Ctrl") && new HotkeyBinding(true, false, false, 38).Format().Contains("↑"));
        Assert(new HotkeyBinding(true, false, true, 'L').Format() == "Ctrl + Shift + L");

        // Safe bare F1..F12, Numpad, Media keys
        for (int vk = 0x70; vk <= 0x7B; ++vk) Assert(new HotkeyBinding(false, false, false, vk).IsSafeForGame());
        for (int vk = 0x60; vk <= 0x6F; ++vk) Assert(new HotkeyBinding(false, false, false, vk).IsSafeForGame());
        for (int vk = 0xB0; vk <= 0xB3; ++vk) Assert(new HotkeyBinding(false, false, false, vk).IsSafeForGame());
        Assert(new HotkeyBinding(false, false, false, 0x78).Format() == "F9");

        // RadioSettings Load/Save/Migration/Mirroring/Clamping in isolated temp directory
        var settingsDir = Path.Combine(Path.GetTempPath(), "DirtRadio-Settings-" + Guid.NewGuid().ToString("N"));
        try {
            // Defaults when directory doesn't exist
            var def = RadioSettings.Load(settingsDir);
            Assert(def.Volume == 35 && def.AutoStart && !def.AutoConnect && def.OsdEnabled && def.OsdCorner == OsdCorner.TopRight);
            Assert(Math.Abs(def.OsdDurationSec - 3.5) < 0.001 && def.OsdOpacityPercent == 88 && def.DuckPercent == 15);
            Assert(def.SoftFadeIn && !def.MuteWhenUnfocused && def.Hotkeys.Count == Enum.GetValues<HotkeyAction>().Length);
            Assert(!RadioSettings.HasLibraryProfile(settingsDir));

            // Legacy migration from volume.txt and autostart.txt
            Directory.CreateDirectory(settingsDir);
            File.WriteAllText(Path.Combine(settingsDir, "volume.txt"), "73");
            File.WriteAllText(Path.Combine(settingsDir, "autostart.txt"), "0");
            var migrated = RadioSettings.Load(settingsDir);
            Assert(migrated.Volume == 73 && !migrated.AutoStart);

            // Save settings.json + mirror autostart.txt and volume.txt
            migrated.Volume = 62;
            migrated.Muted = true;
            migrated.AutoStart = true;
            migrated.AutoConnect = true;
            migrated.OsdEnabled = false;
            migrated.OsdCorner = OsdCorner.BottomLeft;
            migrated.OsdDurationSec = 5.5;
            migrated.OsdOpacityPercent = 75;
            migrated.DuckPercent = 25;
            migrated.SoftFadeIn = false;
            migrated.MuteWhenUnfocused = true;
            migrated.WindowX = 120;
            migrated.WindowY = 85;
            migrated.Hotkeys[HotkeyAction.Like] = new HotkeyBinding(false, false, false, 0x78); // F9
            RadioSettings.Save(settingsDir, migrated);

            Assert(File.Exists(Path.Combine(settingsDir, "settings.json")));
            Assert(File.ReadAllBytes(Path.Combine(settingsDir, "autostart.txt")).SequenceEqual(new byte[] { (byte)'1' }));
            Assert(File.ReadAllText(Path.Combine(settingsDir, "volume.txt")) == "62");

            var reloaded = RadioSettings.Load(settingsDir);
            Assert(reloaded.Volume == 62 && reloaded.Muted && reloaded.AutoStart && reloaded.AutoConnect);
            Assert(!reloaded.OsdEnabled && reloaded.OsdCorner == OsdCorner.BottomLeft);
            Assert(Math.Abs(reloaded.OsdDurationSec - 5.5) < 0.001 && reloaded.OsdOpacityPercent == 75 && reloaded.DuckPercent == 25);
            Assert(!reloaded.SoftFadeIn && reloaded.MuteWhenUnfocused && reloaded.WindowX == 120 && reloaded.WindowY == 85);
            Assert(reloaded.GetHotkey(HotkeyAction.Like) == new HotkeyBinding(false, false, false, 0x78));

            var cloned = reloaded.Clone();
            cloned.Hotkeys[HotkeyAction.Mute] = default;
            Assert(reloaded.GetHotkey(HotkeyAction.Mute) != default);

            Assert(!reloaded.GuestSubscriptionConfirmed);
            reloaded.GuestSubscriptionConfirmed = true;
            RadioSettings.Save(settingsDir, reloaded);
            Assert(RadioSettings.Load(settingsDir).Clone().GuestSubscriptionConfirmed);
            reloaded.GuestSubscriptionConfirmed = false;
            reloaded.AutoStart = false;
            RadioSettings.Save(settingsDir, reloaded);
            Assert(!RadioSettings.Load(settingsDir).GuestSubscriptionConfirmed);
            foreach (string invalid in new[] { "{", "null" }) {
                File.WriteAllText(Path.Combine(settingsDir, "settings.json"), invalid);
                var recovered = RadioSettings.Load(settingsDir);
                Assert(!recovered.AutoStart && !recovered.AutoConnect && !recovered.GuestSubscriptionConfirmed);
                RadioSettings.Save(settingsDir, recovered);
                Assert(!RadioSettings.LoadAutoStart(settingsDir));
            }
            RadioSettings.SaveAutoStart(settingsDir, true);

            // Clamping out-of-range values
            File.WriteAllText(Path.Combine(settingsDir, "settings.json"),
                """{"Volume":999,"OsdDurationSec":99,"OsdOpacityPercent":5,"DuckPercent":1,"Hotkeys":{}}""");
            var clamped = RadioSettings.Load(settingsDir);
            Assert(clamped.Volume == 100 && Math.Abs(clamped.OsdDurationSec - 8.0) < 0.001);
            Assert(clamped.OsdOpacityPercent == 30 && clamped.DuckPercent == 5 && clamped.Hotkeys.Count == Enum.GetValues<HotkeyAction>().Length);

            // Corrupt JSON falls back cleanly to safe defaults
            File.WriteAllText(Path.Combine(settingsDir, "settings.json"), "{broken json!!!");
            var fallback = RadioSettings.Load(settingsDir);
            Assert(fallback.Volume == 35 && fallback.OsdEnabled && fallback.Hotkeys.Count == Enum.GetValues<HotkeyAction>().Length);

            // HasLibraryProfile checks
            string libDir = Path.Combine(settingsDir, "Library-v2");
            Directory.CreateDirectory(libDir);
            Assert(!RadioSettings.HasLibraryProfile(settingsDir));
            File.WriteAllText(Path.Combine(libDir, "marker"), "1");
            Assert(RadioSettings.HasLibraryProfile(settingsDir));

            // Legacy static helpers
            Assert(RadioSettings.LoadAutoStart(settingsDir));
            RadioSettings.SaveAutoStart(settingsDir, false);
            Assert(!RadioSettings.LoadAutoStart(settingsDir));
            Assert(File.ReadAllBytes(Path.Combine(settingsDir, "autostart.txt")).SequenceEqual(new byte[] { (byte)'0' }));
            RadioSettings.SaveAutoStart(settingsDir, true);
            Assert(RadioSettings.LoadAutoStart(settingsDir));
            File.WriteAllText(Path.Combine(settingsDir, "autostart.txt"), "  0\r\n");
            Assert(!RadioSettings.LoadAutoStart(settingsDir));

            var playerPathFile = Path.Combine(settingsDir, "player_path.txt");
            RadioSettings.SavePlayerPath(settingsDir, null);
            RadioSettings.SavePlayerPath(settingsDir, "");
            RadioSettings.SavePlayerPath(settingsDir, "DirtRadio.exe");
            RadioSettings.SavePlayerPath(settingsDir, @"C:\Games\Dirt Town\PlayerChecks.exe");
            Assert(!File.Exists(playerPathFile));

            var exePath = @"C:\Games\Dirt Town\DirtRadio.exe";
            RadioSettings.SavePlayerPath(settingsDir, exePath);
            Assert(File.Exists(playerPathFile));
            Assert(File.ReadAllBytes(playerPathFile).SequenceEqual(Encoding.UTF8.GetBytes(exePath)));
            var stamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(playerPathFile, stamp);
            RadioSettings.SavePlayerPath(settingsDir, exePath);
            Assert(File.GetLastWriteTimeUtc(playerPathFile) == stamp);
            var movedPath = @"D:\Steam\Dirt Town\DirtRadio.exe";
            RadioSettings.SavePlayerPath(settingsDir, movedPath);
            Assert(File.ReadAllText(playerPathFile) == movedPath);
        } finally {
            if (Directory.Exists(settingsDir)) Directory.Delete(settingsDir, true);
        }
    }

    private static void TestDiagnosticsAndSanitizer()
    {
        // SteamID64 masking
        string s1 = LogSanitizer.Sanitize("peer 76561198012345678 connected to 76561199000009876");
        Assert(!s1.Contains("76561198012345678") && !s1.Contains("76561199000009876"));
        Assert(s1.Contains("steam:***_5678") && s1.Contains("steam:***_9876"));

        // User path masking
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string s2 = LogSanitizer.Sanitize($@"path C:\Users\TestUser\AppData\Local\DirtTownRadio and {userProfile}\Secret");
        Assert(!s2.Contains("TestUser") && s2.Contains("%USERPROFILE%"));
        if (!string.IsNullOrEmpty(userProfile)) Assert(!s2.Contains(userProfile, StringComparison.OrdinalIgnoreCase));

        // URL query/fragment stripping
        string s3 = LogSanitizer.Sanitize("nav https://music.yandex.ru/album/48/track/123?token=secret123&uid=99#frag done");
        Assert(s3.Contains("https://music.yandex.ru/album/48/track/123"));
        Assert(!s3.Contains("secret123") && !s3.Contains("uid=99") && !s3.Contains("#frag"));

        // Token / cookie / session / password / authorization redaction
        string s4 = LogSanitizer.Sanitize("token=abc12345 sessionid=xyz999 password=myPass123 oauth=\"tok_777\"");
        Assert(!s4.Contains("abc12345") && !s4.Contains("xyz999") && !s4.Contains("myPass123") && !s4.Contains("tok_777"));
        Assert(s4.Contains("[REDACTED]"));

        string s5 = LogSanitizer.Sanitize("Authorization: Bearer super_secret_jwt_token\nCookie: Session_id=very_secret_cookie");
        Assert(!s5.Contains("super_secret_jwt_token") && !s5.Contains("very_secret_cookie"));
        Assert(s5.Contains("[REDACTED]"));

        // DiagnosticLog + BuildSafeReport safety checks
        var diagDir = Path.Combine(Path.GetTempPath(), "DirtRadio-Diag-" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(diagDir);
            File.WriteAllText(Path.Combine(diagDir, "radio_native.log"),
                "boot ok peer=76561198999994321 path=C:\\Users\\PrivatePerson\\AppData\\Local\\DirtTownRadio\n");
            string libDir = Path.Combine(diagDir, "Library-v2");
            Directory.CreateDirectory(libDir);
            File.WriteAllText(Path.Combine(libDir, "Cookies"), "SUPER_SECRET_COOKIE_DATA_NEVER_READ");

            var log = new DiagnosticLog(diagDir);
            log.Write("test", "hello 76561198111112222 token=hidden_secret");
            var recent = log.Recent(10);
            Assert(recent.Count == 1);
            Assert(recent[0].Contains("steam:***_2222") && !recent[0].Contains("76561198111112222") && !recent[0].Contains("hidden_secret"));

            var snapshot = new DiagSnapshot(
                [
                    new DiagCheck("Игра", DiagLevel.Ok, "Подключена"),
                    new DiagCheck("WINMM.dll", DiagLevel.Ok, "v0.3.0"),
                    new DiagCheck("WebView2", DiagLevel.Ok, "Найден"),
                    new DiagCheck("Плеер", DiagLevel.Info, "Не запущен"),
                    new DiagCheck("Синхронизация", DiagLevel.Warn, "Ожидание"),
                    new DiagCheck("Автозапуск", DiagLevel.Ok, "Включён")
                ],
                "Запустите игру и войдите в Яндекс Музыку.",
                "Готово к проверке");

            string report = log.BuildSafeReport(snapshot, "0.3.0-preview.1", diagDir);
            Assert(report.Contains("0.3.0-preview.1"));
            Assert(report.Contains("steam:***_4321") && report.Contains("steam:***_2222"));
            Assert(!report.Contains("76561198999994321") && !report.Contains("76561198111112222"));
            Assert(!report.Contains("PrivatePerson") && !report.Contains("hidden_secret"));
            Assert(!report.Contains("SUPER_SECRET_COOKIE_DATA_NEVER_READ"));
            Assert(!report.Contains(Path.GetFileName(diagDir)));
            File.WriteAllText(Path.Combine(diagDir, "radio_player.log"), "Now playing: PrivateFixture (id=999, album=888)");
            var emptyLog = new DiagnosticLog();
            Assert(!emptyLog.BuildSafeReport(snapshot, "fixture", diagDir).Contains("PrivateFixture"));
            File.WriteAllText(Path.Combine(diagDir, "radio_native.log"), new string('X', 65537) + "OversizedFixture");
            Assert(!emptyLog.BuildSafeReport(snapshot, "fixture", diagDir).Contains("OversizedFixture"));

            // Ring buffer caps at 200 entries and log file stays <= 64 KiB
            for (int i = 0; i < 240; ++i) log.Write("spam", $"entry-{i} " + new string('x', 300));
            Assert(log.Recent(500).Count == 200);
            Assert(new FileInfo(Path.Combine(diagDir, "radio_player.log")).Length <= 65536);
        } finally {
            if (Directory.Exists(diagDir)) Directory.Delete(diagDir, true);
        }
    }

    private static void TestOverlayPosition()
    {
        var work = new Rectangle(0, 0, 1920, 1040);
        var size = new Size(356, 86);

        // Full screen workArea anchor — all 4 corners
        Assert(OverlayHud.ComputePosition(work, work, size, OsdCorner.TopLeft, 20) == new Point(20, 20));
        Assert(OverlayHud.ComputePosition(work, work, size, OsdCorner.TopRight, 20) == new Point(1920 - 356 - 20, 20));
        Assert(OverlayHud.ComputePosition(work, work, size, OsdCorner.BottomLeft, 20) == new Point(20, 1040 - 86 - 20));
        Assert(OverlayHud.ComputePosition(work, work, size, OsdCorner.BottomRight, 20) == new Point(1920 - 356 - 20, 1040 - 86 - 20));

        // Windowed game anchor inside workArea — all 4 corners
        var game = new Rectangle(200, 150, 1280, 720);
        Assert(OverlayHud.ComputePosition(game, work, size, OsdCorner.TopLeft, 20) == new Point(220, 170));
        Assert(OverlayHud.ComputePosition(game, work, size, OsdCorner.TopRight, 20) == new Point(1480 - 356 - 20, 170));
        Assert(OverlayHud.ComputePosition(game, work, size, OsdCorner.BottomLeft, 20) == new Point(220, 870 - 86 - 20));
        Assert(OverlayHud.ComputePosition(game, work, size, OsdCorner.BottomRight, 20) == new Point(1480 - 356 - 20, 870 - 86 - 20));

        // Borderless fullscreen extending under taskbar clamps bottom inside workArea
        var borderless = new Rectangle(0, 0, 1920, 1080);
        foreach (OsdCorner c in Enum.GetValues<OsdCorner>()) {
            var p = OverlayHud.ComputePosition(borderless, work, size, c, 20);
            Assert(work.Contains(new Rectangle(p, size)));
        }

        // Off-screen anchors clamp strictly inside workArea
        foreach (var off in new[] { new Rectangle(-500, -300, 800, 600), new Rectangle(1700, 900, 1280, 720), new Rectangle(5000, 5000, 400, 300) }) {
            foreach (OsdCorner c in Enum.GetValues<OsdCorner>()) {
                var p = OverlayHud.ComputePosition(off, work, size, c, 20);
                Assert(work.Contains(new Rectangle(p, size)));
            }
        }

        // Negative-coordinate secondary monitor
        var leftMon = new Rectangle(-1920, 0, 1920, 1040);
        foreach (OsdCorner c in Enum.GetValues<OsdCorner>()) {
            var p = OverlayHud.ComputePosition(leftMon, leftMon, size, c, 20);
            Assert(leftMon.Contains(new Rectangle(p, size)));
        }

        // Tiny workArea smaller than overlay does not throw
        var tiny = new Rectangle(10, 10, 200, 50);
        var tinyPos = OverlayHud.ComputePosition(tiny, tiny, size, OsdCorner.BottomRight, 20);
        Assert(tinyPos == new Point(10, 10));
    }

    private static void TestUiAndDialogs(string? screenshotPath)
    {
        var uiDir = Path.Combine(Path.GetTempPath(), "DirtRadio-UI-" + Guid.NewGuid().ToString("N"));
        try {
            using (var defaultForm = new ConsoleWindow()) {
                Assert(defaultForm.Controls.OfType<CheckBox>().Count() == 4);
            }

            using var form = new ConsoleWindow(settingsFolder: uiDir);
            Realize(form);
            form.PerformAutoScale();
            form.PerformLayout();

            if (!string.IsNullOrWhiteSpace(screenshotPath)) {
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(screenshotPath, System.Drawing.Imaging.ImageFormat.Png);
            }

            var checks = form.Controls.OfType<CheckBox>().ToArray();
            Assert(checks.Length == 4);
            var consent = checks.Single(c => (c.AccessibleName ?? "").Contains("разрешаю"));
            var autoLaunch = checks.Single(c => c.AccessibleName == "Запускать пульт вместе с игрой");
            var autoConnect = checks.Single(c => c.AccessibleName == "Подключаться автоматически после входа");
            var autoLabel = form.Controls.OfType<Label>().Single(l => l.Text == "Запускать пульт вместе с игрой");
            var autoConnectLabel = form.Controls.OfType<Label>().Single(l => l.Text == "Подключаться автоматически после входа");
            var arm = form.Controls.OfType<Button>().Single(x => x.Text == "Подключить радио");

            Assert(!arm.Enabled && !consent.Checked);
            consent.Checked = true;
            Assert(!arm.Enabled && !consent.Checked);
            Assert(!autoConnect.Checked && !autoConnect.Enabled);
            Assert(autoLaunch.Checked && autoLaunch.Enabled);
            autoLaunch.Checked = false;
            Assert(!RadioSettings.LoadAutoStart(uiDir));
            autoLaunch.Checked = true;
            Assert(RadioSettings.LoadAutoStart(uiDir));

            var volume = form.Controls.OfType<TrackBar>().Single();
            volume.Value = 81;
            Assert(form.Controls.OfType<Label>().Any(l => l.Text == "81 %"));

            // Strict containment and zero overlaps across entire ConsoleWindow + face panel
            VerifyNoOverlaps(form);
            Assert(consent.Bottom < autoLaunch.Top && consent.Bottom < autoLabel.Top);
            Assert(autoLaunch.Bottom < autoConnect.Top && autoLabel.Bottom < autoConnectLabel.Top);
            Assert(autoConnect.Bottom < arm.Top && autoConnectLabel.Bottom < arm.Top);

            using var orphanAuto = new ConsoleWindow(new LaunchOptions(true, int.MaxValue), uiDir);
            Assert(orphanAuto.Controls.OfType<CheckBox>().Count() == 4);

            TestStationScreens(form, uiDir, screenshotPath);
            TestDriveScreens(screenshotPath);

            // SettingsDialog geometry & controls
            var loaded = RadioSettings.Load(uiDir);
            foreach (HotkeyAction act in Enum.GetValues<HotkeyAction>()) {
                Assert(!string.IsNullOrWhiteSpace(SettingsDialog.ActionLabel(act)));
            }
            using (var settingsDlg = new SettingsDialog(loaded)) {
                Realize(settingsDlg);
                settingsDlg.PerformAutoScale();
                settingsDlg.PerformLayout();
                VerifyNoOverlaps(settingsDlg);
                var listBoxes = settingsDlg.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<ListBox>()).ToArray();
                Assert(listBoxes.Length == 1 && listBoxes[0].Items.Count == Enum.GetValues<HotkeyAction>().Length);
            }

            // HistoryDialog title formatting & geometry
            Assert(HistoryDialog.FormatTitle(new HistoryEntry(DateTimeOffset.Now, 1, 2, "Song", "Band")) == "Band — Song");
            Assert(HistoryDialog.FormatTitle(new HistoryEntry(DateTimeOffset.Now, 1, 2, "SoloTrack", "")) == "SoloTrack");
            Assert(HistoryDialog.FormatTitle(new HistoryEntry(DateTimeOffset.Now, 1, 2, "", "")) == "Без названия");

            // DiagnosticsDialog geometry & RefreshData
            var diagRadio = new Radio(0, loaded);
            using (var diagDlg = new DiagnosticsDialog(diagRadio, uiDir, "0.3.0-preview.1")) {
                Realize(diagDlg);
                diagDlg.PerformAutoScale();
                diagDlg.PerformLayout();
                VerifyNoOverlaps(diagDlg);
                diagDlg.RefreshData();
            }

            // HistoryDialog geometry & Reload
            using (var histDlg = new HistoryDialog(diagRadio)) {
                Realize(histDlg);
                histDlg.PerformAutoScale();
                histDlg.PerformLayout();
                VerifyNoOverlaps(histDlg);
                histDlg.Reload();
                var playHost = histDlg.Controls.OfType<Button>().Single(b => b.Text == "Включить (хост)");
                Assert(!playHost.Enabled);
            }

            // OverlayHud click-through Win32 styles & 100% opacity cap without flashing a visible window
            Assert(OverlayHud.ComputeOpacity(100) < 1.0 && OverlayHud.ComputeOpacity(100) <= 0.996);
            Assert(OverlayHud.ComputeOpacity(150) < 1.0 && OverlayHud.ComputeOpacity(150) <= 0.996);
            Assert(Math.Abs(OverlayHud.ComputeOpacity(30) - 0.30) < 0.0001);
            Assert(Math.Abs(OverlayHud.ComputeOpacity(88) - 0.88) < 0.0001);
            using (var hud = new OverlayHud()) {
                Assert(hud.FormBorderStyle == FormBorderStyle.None);
                Assert(!hud.ShowInTaskbar && hud.TopMost);
                hud.Opacity = OverlayHud.ComputeOpacity(100);
                Assert(hud.Opacity < 1.0 && hud.Opacity <= 0.996);
                IntPtr hwnd = hud.Handle;
                Assert(hwnd != IntPtr.Zero && !hud.Visible);
                long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                Assert((exStyle & WS_EX_NOACTIVATE) != 0);
                Assert((exStyle & WS_EX_TRANSPARENT) != 0);
                Assert((exStyle & WS_EX_TOOLWINDOW) != 0);
                Assert((exStyle & WS_EX_TOPMOST) != 0);
                Assert((exStyle & WS_EX_LAYERED) != 0);
            }

            // Yandex desktop DPI sizing: must stay strictly above Yandex Music's 768 CSS px desktop breakpoint at 100-200% DPI
            foreach (var (dpi, wa) in new[] {
                (96, new Rectangle(0, 0, 1920, 1040)),
                (120, new Rectangle(0, 0, 1920, 1040)),
                (144, new Rectangle(0, 0, 1920, 1040)),
                (144, new Rectangle(0, 0, 2560, 1400)),
                (192, new Rectangle(0, 0, 3840, 2100)),
                (120, new Rectangle(0, 0, 1366, 728)),
                (144, new Rectangle(0, 0, 1280, 680)),
            }) {
                var (client, minSize) = Yandex.ComputeDesktopSizes(dpi, wa);
                double scale = dpi / 96.0;
                Assert(client.Width / scale >= 820.0 && client.Width <= wa.Width);
                Assert(client.Height <= wa.Height);
                Assert(minSize.Width / scale >= 820.0 && minSize.Width <= client.Width);
            }

            // Orphan --autostart with dead PID must not overwrite saved WindowX/WindowY in settings.json
            var posDir = Path.Combine(Path.GetTempPath(), "DirtRadio-ExitPos-" + Guid.NewGuid().ToString("N"));
            try {
                var saved = new RadioSettings { WindowX = 222, WindowY = 111, Volume = 55 };
                RadioSettings.Save(posDir, saved);
                using (var orphan = new ConsoleWindow(new LaunchOptions(true, int.MaxValue), posDir)) {
                    Realize(orphan);
                }
                var after = RadioSettings.Load(posDir);
                Assert(after.WindowX == 222 && after.WindowY == 111 && after.Volume == 55);
            } finally {
                if (Directory.Exists(posDir)) Directory.Delete(posDir, true);
            }
        } finally {
            if (Directory.Exists(uiDir)) Directory.Delete(uiDir, true);
        }
    }
}
