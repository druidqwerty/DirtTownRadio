using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace DirtRadio;

internal static partial class Checks
{
    private static void TestDriveControls()
    {
        const int stamp = 15000;
        var f = new Frame(stamp, Role.Host, 4, 0, 0, 0, 30);
        var song = new Track(123, 45, 10000, 180000, true, "Дорога", Artist: "Тест");
        var dial = new DriveDial();
        Assert(dial.Current(stamp) == null);
        dial.Observe(f, song, Command.Listen, stamp);
        var first = dial.Current(stamp)!.Value;
        Assert(first.IsLeader && !dial.Request(first, -1, stamp) && !dial.Request(first, song.Duration, stamp));
        Assert(dial.Request(first, 5000, stamp) && dial.Request(first, 100000, stamp + 1));
        dial.Observe(f, song with { Position = 10100 }, Command.Listen, stamp + 100);
        Assert(dial.Take(f, stamp + 101, false) == new DialSeek(first, 100000, stamp + 1));
        Assert(dial.Take(f, stamp + 102, false) == null);
        Assert(!dial.Request(first, 0, stamp + 751));
        Assert(!dial.Request(first, 0, stamp + 99));
        foreach (var bad in new[] { f with { Role = Role.Guest }, f with { Role = Role.Solo },
            f with { Role = Role.Waiting }, f with { Flags = 0 }, f with { Stamp = stamp - 501 }, f with { Stamp = stamp + 101 } }) {
            Assert(dial.Request(first, 0, stamp + 100));
            Assert(dial.Take(bad, stamp + 100, false) == null && dial.Take(f, stamp + 100, false) == null);
        }
        Assert(dial.Request(first, 0, stamp + 100) && dial.Take(f, stamp + 101, true) == null);
        foreach (var other in new[] { song with { Album = 46 }, song with { Id = 124 }, song with { Playing = false },
            song with { Reliable = false }, song with { Duration = 180001 }, song with { AuthRequired = true } }) {
            dial.Observe(f, song, Command.Listen, stamp);
            var before = dial.Current(stamp)!.Value;
            Assert(dial.Request(before, 4250, stamp));
            dial.Observe(f, other, Command.Listen, stamp + 20);
            dial.Observe(f, song, Command.Listen, stamp + 40);
            Assert(dial.Take(f, stamp + 41, false) == null && !dial.Request(before, 0, stamp + 41));
        }
        foreach (Role role in Enum.GetValues<Role>()) {
            var frame = f with { Role = role };
            dial.Observe(frame, song, Command.Listen, stamp);
            var target = dial.Current(stamp);
            Assert(target.HasValue == (role != Role.Waiting));
            if (target is { } t) Assert(dial.Request(t, 12000, stamp) == (role == Role.Host || role == Role.Solo));
            dial.Clear();
            Assert(dial.Current(stamp) == null && dial.Take(frame, stamp, false) == null);
        }
        var relay = f with { Flags = 8, SeatedListeners = 1 };
        dial.Observe(relay, song, Command.Relay, stamp);
        var live = dial.Current(stamp)!.Value;
        Assert(dial.Request(live, 0, stamp) && dial.Take(relay, stamp, false)?.Position == 0);
        Assert(dial.Request(live, 4000, stamp));
        dial.Observe(relay, song, Command.Relay, stamp + 600);
        Assert(dial.Take(relay with { Stamp = stamp + 651 }, stamp + 651, false) == null);
        dial.Observe(relay, song, Command.Quiet, stamp + 652);
        Assert(!dial.Current(stamp + 652).HasValue);

        Assert(DriveDial.Clock(0) == "0:00" && DriveDial.Clock(3599999) == "59:59");
        Assert(DriveDial.Clock(3600000) == "1:00:00" && DriveDial.Clock(86400000) == "24:00:00");
        foreach (int scale in new[] { 96, 120, 144, 192 }) {
            int width = 460 * scale / 96, padding = (int)Math.Round(49 * scale / 96d);
            foreach (int duration in new[] { 1000, 180000, 3600000, 86400000 }) {
                int? At(int x) => DriveDial.PositionAt(x, width, padding, duration);
                Assert(At(padding - 1) == null && At(width - padding + 1) == null);
                Assert(At(padding) == 0 && At(width - padding) == DriveDial.LastPosition(duration));
                Assert(Math.Abs(At(width / 2)!.Value - duration / 2) <= duration / (width - 2 * padding));
                int last = -1;
                for (int x = padding; x <= width - padding; ++x) {
                    int at = At(x)!.Value;
                    if (at < last || at >= duration) throw new Exception($"Non-monotone timeline at {x} / {width}");
                    last = at;
                }
            }
        }
        Assert(DriveDial.PositionAt(1, 1, 3, 10000) == null && DriveDial.PositionAt(100, 240, 12, 0) == null);

        var radio = new Radio(0, new RadioSettings { Volume = 72, DuckPercent = 12 });
        var events = new List<OsdEvent>();
        radio.NotifyOsd += events.Add;
        radio.SetHoldDuck(true);
        Assert(!radio.HoldingDuck && radio.EffectiveVolume == 72);
        typeof(Radio).GetProperty(nameof(Radio.Enabled))!.SetValue(radio, true);
        radio.SetHoldDuck(true);
        radio.SetHoldDuck(true);
        Assert(events.Count == 1 && radio.HoldingDuck && !radio.Ducked && radio.EffectiveVolume == 12);
        radio.ToggleDuck(); radio.SetHoldDuck(false);
        Assert(radio.Ducked && !radio.HoldingDuck && radio.EffectiveVolume == 12);
        radio.SetHoldDuck(true); radio.ToggleDuck();
        Assert(!radio.Ducked && radio.HoldingDuck && radio.EffectiveVolume == 12);
        radio.Volume = 8;
        Assert(radio.EffectiveVolume == 8);
        radio.Mute(); radio.Volume = 61; radio.SetHoldDuck(false);
        Assert(radio.EffectiveVolume == 0 && radio.Muted);
        radio.Mute(); radio.SetHoldDuck(true); radio.GameFocused = false;
        Assert(!radio.HoldingDuck && radio.EffectiveVolume == 61);
        radio.SetHoldDuck(true);
        Assert(!radio.HoldingDuck);
        const BindingFlags bridgeFields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(Radio).GetField("role", bridgeFields)!.SetValue(radio, Role.Guest);
        foreach (string name in new[] { "InVehicle", "HasFreshFrame", "HasHostProgram" })
            typeof(Radio).GetProperty(name)!.SetValue(radio, true);
        void Warn(long now) => typeof(Radio).GetMethod("CheckSilenceWarning", bridgeFields)!.Invoke(radio, new object[] { now, 61 });
        int beforeWarning = events.Count;
        Warn(1000); Warn(6200); radio.GameFocused = true; Warn(6300);
        Assert(events.Count == beforeWarning);
        Warn(11300); Warn(17000);
        Assert(events.Count == beforeWarning + 1 && events[^1].Warning);
        radio.SetHoldDuck(true); radio.Disconnect();
        Assert(!radio.HoldingDuck && radio.Volume == 61);
        radio.ToggleBookmark(); radio.ShowNowPlaying();
        Assert(!radio.CanBookmark && radio.Bookmarks.Count == 0 && radio.SeekTarget == null);
        Assert(!radio.PlayHistoryEntry(new HistoryEntry(DateTimeOffset.UnixEpoch, 123, 45, "Test", "")));
        var card = new OsdEvent("Тайное название", "Тайный автор", Progress: new(40000, 90000, "ГОСТЬ"));
        Assert(card.ForDisplay(false) == card);
        var privateCard = card.ForDisplay(true);
        Assert(!privateCard.ToString().Contains("Тайн") && privateCard.Progress == card.Progress);
        var volume = new OsdEvent("Тише", "Тайный трек", 15, TextKind: OsdText.Action).ForDisplay(true);
        Assert(volume.Title == "Тише" && volume.VolumePercent == 15 && !volume.Subtitle.Contains("Тайн"));
        var warning = new OsdEvent("Тишина", "Проверьте плеер", Warning: true, TextKind: OsdText.Plain);
        Assert(warning.ForDisplay(true) == warning);
    }

    private static void TestDriveScreens(string? path)
    {
        static void Capture(Form window, string? file, string suffix)
        {
            if (string.IsNullOrEmpty(file)) return;
            using var bmp = new Bitmap(window.Width, window.Height);
            window.DrawToBitmap(bmp, new Rectangle(Point.Empty, window.Size));
            bmp.Save(Path.ChangeExtension(file, suffix + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        var station = new Radio();
        var history = (List<HistoryEntry>)station.History;
        for (int i = 0; i < 12; ++i) {
            var entry = new HistoryEntry(DateTimeOffset.UnixEpoch.AddMinutes(i * 3), (ulong)i + 100, 42,
                i == 11 ? "Дорога на север" : "Проверка радио • " + (i + 1), "Тестовая станция");
            history.Add(entry);
            if (i % 3 == 2) station.Bookmarks.Toggle(entry);
        }
        using (var h = new HistoryDialog(station)) {
            Realize(h); h.PerformAutoScale(); h.PerformLayout(); VerifyNoOverlaps(h);
            Capture(h, path, "history");
            h.Controls.OfType<CheckBox>().Single().Checked = true;
            Assert(h.Controls.OfType<ListBox>().Single().Items.Count == 4);
            Capture(h, path, "bookmarks");
        }
        using (var s = new SettingsDialog(new RadioSettings { OsdHideTitles = true })) {
            Realize(s); s.PerformAutoScale(); s.PerformLayout(); VerifyNoOverlaps(s);
            s.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<ListBox>()).Single().TopIndex = 3;
            Capture(s, path, "settings");
        }
        using (var hud = new OverlayHud()) {
            Realize(hud);
            var card = new OsdEvent("Дорога на север", "Тестовая станция", Progress: new AirTime(64000, 182000, "ХОСТ   /   ГОСТЕЙ В МАШИНАХ: 2   ·   35 %   ★"));
            hud.SetCard(card, false); Capture(hud, path, "card");
            hud.SetCard(card, true); Capture(hud, path, "private");
            Assert(!hud.Visible && hud.Height > 90);
        }
        using var scale = new ConsoleWindow.TrackTimeScale { Size = new Size(460, 24) };
        Realize(scale);
        int calls = 0, position = -1;
        scale.SeekRequested += (_, ms) => { calls++; position = ms; };
        var host = new DialTarget(12, 34, 180000, Role.Host, 1);
        void Mouse(string name, int x) => typeof(ConsoleWindow.TrackTimeScale).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(scale, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, 12, 0) });
        scale.SetTime(20000, 180000, host with { Source = Role.Guest });
        Mouse("OnMouseDown", 80); Mouse("OnMouseUp", 230);
        Assert(!scale.TabStop && calls == 0);
        scale.SetTime(20000, 180000, host);
        Mouse("OnMouseDown", 80); Mouse("OnMouseMove", 230);
        Assert(scale.TabStop && calls == 0);
        Mouse("OnMouseUp", 230);
        Assert(calls == 1 && position == 90000);
        Mouse("OnMouseDown", 260); Mouse("OnMouseUp", 459);
        Mouse("OnMouseDown", 250); scale.SetTime(0, 180000, host with { Id = 13 }); Mouse("OnMouseUp", 250);
        Assert(calls == 1 && !scale.Capture);
    }
}
