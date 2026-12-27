using System;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace DirtRadio;

internal static partial class Checks
{
    private static void TestHostStation()
    {
        // Two independent tuner/speaker pairs and a real anonymous two-lane mapping.
        // No network, user files, running game, or media are involved.
        using var map = MemoryMappedFile.CreateNew(null, 128);
        using var view = map.CreateViewAccessor();
        int sequence = 0;
        var station = new HostStation();
        var host = new Tuner(); var guest = new Tuner();
        var driver = new Mixer(); var otherCar = new Mixer();
        var media = new Track(313, 41, 12000, 220000, true, "Проверка");
        var h = new Frame(10000, Role.Host, 12, 0, 0, 0, 0, SeatedListeners: 1, ConnectedPeers: 1);
        for (int step = 0; step < 128; ++step) {
            long now = 10000 + step * 125;
            bool inside = step < 10 || step >= 114;
            // Seat reports are briefly lost twice, including exactly when the host steps out.
            bool listener = step is < 10 or >= 20 and < 60 or >= 74;
            h = h with { Stamp = now, Flags = (inside ? 4u : 0u) | (listener ? 8u : 0u), SeatedListeners = listener ? 1 : 0 };
            var f = station.Observe(h, now);
            Assert(f.NeedsHost && f.Seated == inside);
            var t = media with { Position = media.Position + step * 125 };
            var route = host.Decide(f, t, now).Command;
            station.Sample(f, t, route, now);
            var tx = station.Output(f, now, true, host.Paused);
            Bridge.Publish(view, ref sequence, tx.Stamp, Role.Host, tx.Track);
            if (step == 0) { Assert(tx.Track == null); continue; }
            Assert(route == (inside ? Command.Listen : Command.Relay));
            Assert(tx.Track == t && view.ReadUInt32(96) == 3);
            driver.Grant(10, 1, f, t, 62, now);
            Assert(driver.CanHear(10, 1, f, now, 62, true, false, false) == inside);
            var received = new Frame(now, Role.Guest, view.ReadUInt32(96) | 4, view.ReadUInt64(80),
                view.ReadInt32(88), view.ReadInt32(92), 80, view.ReadUInt64(112));
            var action = guest.Decide(received, t, now).Command;
            if (step < 3) continue;
            Assert(action == Command.Listen);
            otherCar.Grant(11, 2, received, t, 25, now);
            Assert(otherCar.CanHear(11, 2, received, now, 25, true, false, false));
            Assert(!otherCar.CanHear(11, 2, received with { Flags = 3 }, now, 25, true, false, false));
            Assert(!otherCar.CanHear(11, 2, received with { Flags = 5 }, now, 25, true, false, false));
        }
        var lost = h with { Flags = 0, SeatedListeners = 0, Stamp = h.Stamp + 100 };
        var noSeat = station.Observe(lost, lost.Stamp);
        Assert(noSeat.RelayGrace && noSeat.NeedsHost && !noSeat.Seated);
        Assert(station.Output(noSeat, noSeat.Stamp, true, false).Track != null);
        Assert(station.Output(noSeat, noSeat.Stamp, true, true).Track == null);
        var expired = station.Observe(lost with { Stamp = lost.Stamp + 2600 }, lost.Stamp + 2600);
        Assert(!expired.NeedsHost && host.Decide(expired, media, expired.Stamp).Command == Command.Pause);
        station.Observe(h, h.Stamp);
        Assert(!station.Observe(lost with { ConnectedPeers = 0 }, lost.Stamp).NeedsHost);
        Assert(!station.Observe(lost with { Role = Role.Solo, Flags = 8 }, lost.Stamp).NeedsHost);
        Assert(!StationControl.CanSend(Command.Pause, lost, h, h.Stamp, false, false));
        Assert(StationControl.CanSend(Command.Pause, h, h, h.Stamp, true, false));
        station.Sample(h, media, Command.Listen, h.Stamp);
        station.LateSample(h, media, h.Stamp + 410);
        Assert(station.Output(h, h.Stamp + 411, true, false) == (h.Stamp, media));
        station.LateSample(h, null, h.Stamp + 490);
        Assert(station.Output(h, h.Stamp + 490, true, false).Stamp == h.Stamp);
        Assert(station.Output(h with { Stamp = h.Stamp + 751 }, h.Stamp + 751, true, false).Track == null);
        foreach (var stop in new[] { media with { Playing = false }, media with { Id = 314 }, media with { AuthRequired = true } }) {
            station.Sample(h, media, Command.Listen, h.Stamp);
            station.LateSample(h, stop, h.Stamp + 350);
            Assert(!station.Live(h.Stamp + 350));
        }
        view.Write(0, 1);
        Assert(Bridge.Snapshot(view, out var busy) == default && busy);
        view.Write(0, 2); view.Write(4, 0);
        Assert(Bridge.Snapshot(view, out busy) == default && !busy);

        // A transient site pause is not a manual radio stop. A later Play must resume the station.
        host = new Tuner();
        var start = h.Stamp;
        Decision Step(int dt, Track song) => host.Decide(h with { Stamp = start + dt }, song, start + dt);
        Step(0, media); Assert(Step(100, media with { Position = 12100 }).Command == Command.Listen);
        Assert(Step(200, media with { Playing = false }).Command == Command.Quiet && host.Paused);
        Assert(Step(300, media with { Position = 12200 }).Command != Command.Pause && !host.Paused);
        Assert(Step(400, media with { Position = 12300 }).Command == Command.Listen);
        host.Next(); host.Previous(); host.Next();
        Assert(host.NextPending && !host.PreviousPending && Step(500, media).Command == Command.Next);
        host.Sent(Command.Next, start + 500);
        Assert(Step(600, media with { Playing = false }).Command == Command.Quiet && !host.Paused);
        Assert(Step(700, media).Command == Command.Quiet);
        var nextSong = media with { Id = 315, Position = 30 };
        Assert(Step(800, nextSong).Command == Command.Quiet);
        Assert(Step(900, nextSong with { Position = 130 }).Command == Command.Listen);
        host.Toggle();
        Assert(Step(1300, nextSong).Command == Command.Pause && host.Paused);
        host.Toggle();
        host.Next();
        Assert(Step(1600, media).Command != Command.Next && !host.NextPending);
        host.Previous();
        host.Decide(lost with { Stamp = start + 1750 }, media, start + 1750);
        Assert(!host.PreviousPending);
        host.Next(); host.CancelSkip();
        Assert(Step(1900, media).Command != Command.Next);
        host.PrepareHostNavigation();
        Assert(host.Health == SyncState.Waiting);
    }

    private static void TestGuestTuning()
    {
        var guest = new Tuner();
        var old = new Track(10, 1, 2000, 120000, true, "Первая");
        var f = new Frame(5000, Role.Guest, 7, 11, 10000, 160000, 70, 2);
        Decision Read(long now, Track track) => guest.Decide(f with { Stamp = now }, track, now);
        Assert(Read(5000, old).Command == Command.Open);
        guest.Sent(Command.Open, 5000);
        Assert(Read(7000, old).Command == Command.Quiet);
        Assert(Read(9000, old).Command == Command.Open); // navigation did not land
        guest.Sent(Command.Open, 9000);
        Assert(Read(13500, old).Command == Command.Quiet);
        Assert(Read(26000, old).Command == Command.Missing && guest.Issue == TuneIssue.Page);
        guest.RequestResync();
        Assert(Read(26100, old).Command == Command.Open);
        guest.Sent(Command.Open, 26100);
        var wrong = old with { Page = 11, PageAlbum = 2 };
        for (int n = 0; n < 3; ++n) {
            long now = 26200 + n * 2000;
            Assert(Read(now, wrong).Command == Command.Select);
            guest.Rejected(Command.Select, now);
            Assert(Read(now + 250, wrong).Command == Command.Quiet);
        }
        Assert(Read(35000, wrong).Command == Command.Missing && guest.Issue == TuneIssue.Selection);
        Assert(!Radio.TuningHint(guest.Issue).Contains("доступ", StringComparison.OrdinalIgnoreCase));
        var matched = new Track(11, 2, 10000, 160000, true, "Вторая");
        Assert(Read(35100, matched).Command == Command.Quiet);
        Assert(Read(35220, matched with { Position = 10120, Duration = 160950 }).Command == Command.Listen);
        Assert(!(matched with { Duration = 158901 }).DurationConflict(f));
        Assert((matched with { Duration = 161100 }).DurationConflict(f));
        Assert(Read(35300, old).Command == Command.Quiet); // local manual skip
        Assert(Read(35800, old).Command == Command.Open);
        var source = f with { Stamp = 36000 };
        var latest = source with { Song = 13 };
        foreach (Command command in new[] { Command.Open, Command.Start, Command.Select, Command.Seek, Command.Pause }) {
            Assert(!StationControl.CanSend(command, source, latest, 36000, false, true));
            Assert(!StationControl.CanSend(command, source, source, 36000, false, false));
        }
        Assert(StationControl.CanSend(Command.Select, source, source, 36000, false, true));
        f = f with { Song = 12 };
        Assert(Read(36000, old).Command == Command.Quiet);
        f = f with { Song = 13 };
        Assert(Read(36200, old).Command == Command.Quiet);
        Assert(Read(36500, old).Command == Command.Quiet);
        Assert(Read(36700, old).Command == Command.Open);
        guest.Sent(Command.Open, 36700);
        Assert(Read(36800, wrong).Command == Command.Quiet);
        Assert(Read(36900, wrong with { Page = 13 }).Command == Command.Select);
        guest.Sent(Command.Select, 36900);
        var current = matched with { Id = 13, Duration = 120000 };
        Assert(Read(37000, current).Command == Command.Quiet && guest.Issue == TuneIssue.Duration);
        Assert(Read(39700, current).Command == Command.Missing);
        current = current with { Duration = 160000 };
        Assert(Read(39800, current).Command == Command.Quiet);
        Assert(Read(39900, current with { Position = 10100 }).Command == Command.Listen);
        var paused = current with { Playing = false };
        for (int i = 0; i < 3; i++) {
            long now = 40000 + i * 2500;
            Assert(Read(now, paused).Command == Command.Start);
            guest.Sent(Command.Start, now);
            Assert(Read(now + 800, paused).Command == Command.Quiet);
        }
        Assert(Read(49200, paused).Command == Command.Missing && guest.Issue == TuneIssue.Start);
        Assert(Read(50000, paused with { AuthRequired = true }).Command == Command.Quiet);
        Assert(guest.Issue == TuneIssue.SignIn);
        Assert(Read(50100, paused).Command == Command.Start);
        Assert(Read(71000, old).Command == Command.Missing);
        f = f with { Flags = 4 };
        Assert(Read(71100, old).Command == Command.Pause);
        f = f with { Flags = 7 };
        Assert(Read(71200, old).Command == Command.Open);
        guest.Sent(Command.Open, 71200);
        Assert(Read(92000, old).Command == Command.Missing);
        Assert(Read(92100, paused).Command == Command.Start); // delayed manual Play after selection expired
        guest.Sent(Command.Start, 92100);
        Assert(Read(92200, current).Command == Command.Quiet);
        Assert(Read(92300, current with { Position = 10100 }).Command == Command.Listen);
    }

    private static void TestStationScreens(ConsoleWindow form, string folder, string? path)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var radio = (Radio)typeof(ConsoleWindow).GetField("radio", hidden)!.GetValue(form)!;
        var check = form.Controls.OfType<CheckBox>().Single(x => x.AccessibleName!.Contains("подписка"));
        void Set(string property, object value) => typeof(Radio).GetProperty(property)!.SetValue(radio, value);
        void Draw(string suffix) {
            typeof(ConsoleWindow).GetMethod("RefreshPanel", hidden)!.Invoke(form, null);
            form.PerformLayout();
            VerifyNoOverlaps(form);
            if (string.IsNullOrWhiteSpace(path)) return;
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
            bmp.Save(Path.ChangeExtension(path, suffix + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        Assert(!check.Checked && !check.Enabled && !RadioSettings.Load(folder).GuestSubscriptionConfirmed);
        Set(nameof(Radio.Enabled), true); Set(nameof(Radio.HasFreshFrame), true);
        Set(nameof(Radio.AdapterVersion), Radio.ExpectedAdapterVersion);
        Set(nameof(Radio.InVehicle), true);
        typeof(Radio).GetField("role", hidden)!.SetValue(radio, Role.Guest);
        Set(nameof(Radio.Title), "Станция хоста");
        Set(nameof(Radio.Status), "Для приёма эфира подтвердите подписку на этом ПК.");
        Draw("guest");
        Assert(radio.NeedsGuestConfirmation && check.Enabled && !check.Checked);
        check.Checked = true;
        Assert(!radio.NeedsGuestConfirmation && RadioSettings.Load(folder).Clone().GuestSubscriptionConfirmed);
        Set(nameof(Radio.HasHostProgram), true);
        Set(nameof(Radio.Status), Radio.TuningHint(TuneIssue.Selection));
        Draw("retry");
        Assert(form.Controls.OfType<Button>().Single(x => x.Text == "К эфиру").Enabled);
        using (var second = new ConsoleWindow(settingsFolder: folder)) {
            Assert(second.Controls.OfType<CheckBox>().Single(x => x.AccessibleName!.Contains("подписка")).Checked);
        }
        check.Checked = false;
        Assert(radio.NeedsGuestConfirmation && !RadioSettings.Load(folder).GuestSubscriptionConfirmed);
        typeof(Radio).GetField("role", hidden)!.SetValue(radio, Role.Host);
        Set(nameof(Radio.Title), "Дорога на север"); Set(nameof(Radio.Artist), "Тестовая станция");
        Set(nameof(Radio.Status), "Эфир для других машин • у вас без звука");
        Set(nameof(Radio.InVehicle), false); Set(nameof(Radio.SeatedListeners), 1);
        Set(nameof(Radio.TrackPositionMs), 64000); Set(nameof(Radio.TrackDurationMs), 182000);
        var station = (HostStation)typeof(Radio).GetField("station", hidden)!.GetValue(radio)!;
        long now = Environment.TickCount64;
        station.Sample(new Frame(now, Role.Host, 8, 0, 0, 0, 0), new Track(1, 2, 64000, 182000, true, "Test"), Command.Relay, now);
        Draw("host");
        Assert(!radio.NeedsGuestConfirmation && !check.Enabled);
        radio.Disconnect();
    }
}
