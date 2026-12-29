using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DirtRadio;

// Opt-in vertical test: real WinForms thread, full Radio.Pulse, private two-lane mapping, real browser.
// No real game, media, service or sign-in. Inject fixtures into the test assembly only; the shipped
// controller has no special origin, test mode, localhost listener or alternate authorization path.
internal static class RadioFixture
{
    private const string Document = """
        <!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'">
        <section data-test-id="PLAYERBAR_DESKTOP">
          <a id="song" href="/album/8/track/9">Road test</a>
          <input id="volume" type="range" min="0" max="1" step="0.01" value="0.9" data-test-id="CHANGE_VOLUME_SLIDER">
          <input id="clock" type="range" min="0" max="180" step="0.001" value="12" data-test-id="TIMECODE_SLIDER">
          <button aria-label="Like" onclick="likes++">Like</button>
        </section>
        <script>
          const ms=navigator.mediaSession, dial=document.getElementById('clock');
          ms.metadata=new MediaMetadata({title:'Road test',artist:'Offline fixture'});
          ms.playbackState='playing';
          let likes=0, seeks=0;
          function advance(position) {
            dial.value=position/1000;
            ms.setPositionState({duration:180, position:position/1000});
          }
          ms.setActionHandler('seekto',e=>{seeks++;advance(e.seekTime*1000);});
          ms.setActionHandler('pause',()=>ms.playbackState='paused');
          ms.setActionHandler('play',()=>ms.playbackState='playing');
        </script>
        """;

    private static FieldInfo Field(object owner, string name) => owner.GetType().GetField(name,
        BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new Exception("Missing fixture binding: " + name);
    private static void Require(bool ok, string step)
    {
        if (!ok) throw new Exception("Radio fixture: " + step);
    }

    public static async Task Verify(string? screenshotPath)
    {
        string scratch = Directory.CreateTempSubdirectory("DirtRadio-Isolated-").FullName;
        var options = new CoreWebView2EnvironmentOptions("--mute-audio --disable-background-networking --host-resolver-rules=\"MAP * ~NOTFOUND\"");
        var env = await CoreWebView2Environment.CreateAsync(null, scratch, options);
        using var player = new Yandex();
        var view = (WebView2)Field(player, "view").GetValue(player)!;
        _ = player.Handle; _ = view.Handle;
        await view.EnsureCoreWebView2Async(env);
        var core = view.CoreWebView2;
        core.IsMuted = true;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        const string location = Yandex.Origin + "/__offline_radio_fixture__";
        int served = 0;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => {
            bool match = e.Request.Uri == location && e.ResourceContext == CoreWebView2WebResourceContext.Document;
            if (match) ++served;
            e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(match ? Document : "")),
                match ? 200 : 403, match ? "OK" : "Denied", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
        };
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != location;
        using var js = new StreamReader(typeof(RadioFixture).Assembly.GetManifestResourceStream("DirtRadio.controls.js")!);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(js.ReadToEnd());
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationCompleted += (_, e) => ready.TrySetResult(e.IsSuccess);
        core.Navigate(location);
        Require(await ready.Task && served == 1 && await core.ExecuteScriptAsync("typeof advance==='function'") == "true", "local document");
        Field(player, "web").SetValue(player, core);
        Field(player, "loaded").SetValue(player, true);
        var cfg = new RadioSettings { Volume = 64, DuckPercent = 12, SoftFadeIn = false, OsdEnabled = false };
        string local = Path.Combine(scratch, "TestRemote");
        RadioSettings.Save(local, cfg);
        using var panel = new ConsoleWindow(settingsFolder: local);
        Checks.Realize(panel);
        var radio = (Radio)Field(panel, "radio").GetValue(panel)!;
        void Refresh()
        {
            typeof(ConsoleWindow).GetMethod("RefreshPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
            panel.PerformLayout();
        }
        var events = new List<OsdEvent>();
        radio.NotifyOsd += events.Add;
        Field(radio, "player").SetValue(radio, player);
        var bridge = (Bridge)Field(radio, "bridge").GetValue(radio)!;
        using var map = MemoryMappedFile.CreateNew(null, 128);
        using var io = map.CreateViewAccessor();
        Field(bridge, "game").SetValue(bridge, Process.GetCurrentProcess());
        Field(bridge, "io").SetValue(bridge, io);
        var sampling = Field(radio, "sampling");
        int sequence = 0;
        async Task Tick(int position, Role role = Role.Host, uint flags = 12, bool stale = false)
        {
            await core.ExecuteScriptAsync(FormattableString.Invariant($"advance({position})"));
            io.Write(0, ++sequence); io.Write(4, Bridge.Magic);
            io.Write(8, Environment.TickCount64 - (stale ? 900 : 0));
            io.Write(16, role == Role.Guest ? 9UL : 0UL);
            io.Write(24, position); io.Write(28, 180000); io.Write(32, flags); io.Write(36, (uint)role);
            io.Write(40, 55); io.Write(44, flags == 12 || flags == 8 ? 0x0101 : 0x0100);
            io.Write(48, role == Role.Guest ? 8UL : 0UL); io.Write(56, Radio.ExpectedAdapterVersion);
            io.Write(0, ++sequence);
            Field(radio, "nextRead").SetValue(radio, 0L); // Drive by frame, not wall-clock cadence.
            radio.Pulse();
            while ((bool)sampling.GetValue(radio)!) await Task.Delay(5);
            Require(radio.Enabled, "controller disconnected: " + radio.Status);
        }
        async Task VerifyPage(string expression) => Require(await core.ExecuteScriptAsync(expression) == "true", expression);
        try {
            radio.Arm();
            await Tick(10000); await Tick(10100); await Tick(10200);
            Require(radio.Broadcasting && !player.Muted && radio.SeekTarget.HasValue && radio.CanReplayHistory, "host: " + radio.Status);
            Require(io.ReadUInt64(80) == 9UL && io.ReadUInt64(112) == 8UL && io.ReadInt32(96) == 3, "real host lane");
            radio.ToggleBookmark(); radio.ShowNowPlaying();
            Require(radio.Bookmarked && radio.Bookmarks.Count == 1 && radio.History.Count == 1, "local bookmark");
            Require(events[^1].Progress is { Duration: 180000 } && events[^1].Title == "Road test" &&
                !events[^1].ForDisplay(true).ToString().Contains("Road test"), "card and privacy");
            radio.SetHoldDuck(true); await Tick(10300); await Tick(10400);
            await VerifyPage("+volume.value===0.12 && likes===0 && seeks===0");
            Require(!player.Muted && radio.Volume == 64 && radio.Broadcasting, "continuous hold");
            radio.SetHoldDuck(false); await Tick(10500); await Tick(10600);
            await VerifyPage("+volume.value===0.64 && likes===0");
            var dial = radio.SeekTarget!.Value;
            Refresh();
            var timeline = (ConsoleWindow.TrackTimeScale)Field(panel, "timeline").GetValue(panel)!;
            Require(timeline.TabStop && !panel.Visible, "hidden host panel exposes seek");
            radio.RequestSeek(dial, 31000);
            // Release at the halfway mark: exercise the actual control-to-radio binding.
            foreach (string method in new[] { "OnMouseDown", "OnMouseUp" })
                timeline.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(timeline,
                    new object[] { new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left,
                        1, timeline.Width / 2, timeline.Height / 2, 0) });
            await Tick(10700);
            await VerifyPage("seeks===1 && Math.abs(+dial.value-90)<0.3"); // odd client widths round down by half a pixel
            Require(io.ReadInt32(88) < 12000, "never announce an unconfirmed seek");
            await Tick(90000); await Tick(90100);
            Refresh();
            Require(((System.Windows.Forms.Button)Field(panel, "bookmark").GetValue(panel)!).Text == "★", "bookmark button");
            if (!string.IsNullOrEmpty(screenshotPath)) {
                using var image = new System.Drawing.Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(image, new System.Drawing.Rectangle(System.Drawing.Point.Empty, panel.Size));
                image.Save(screenshotPath, System.Drawing.Imaging.ImageFormat.Png);
            }
            await Tick(90200, flags: 8);
            Require(radio.Broadcasting && !radio.InVehicle && player.Muted && io.ReadInt32(88) >= 90000,
                "passenger relay after seek: " + radio.Status);
            radio.RequestSeek(radio.SeekTarget!.Value, 50000);
            await core.ExecuteScriptAsync("song.href='/album/88/track/9'");
            await Tick(90300); await Tick(90400);
            await VerifyPage("seeks===1 && likes===0");
            Require(!radio.Bookmarked && radio.Bookmarks.Count == 1, "different album");
            await core.ExecuteScriptAsync("song.href='/album/8/track/9'");
            await Tick(90500, Role.Guest, 7);
            Require(player.Muted && radio.NeedsGuestConfirmation && !radio.CanBookmark && !radio.CanReplayHistory, "guest consent");
            cfg.GuestSubscriptionConfirmed = true; radio.ApplySettings(cfg);
            await Tick(90600, Role.Guest, 7); await Tick(90700, Role.Guest, 7); await Tick(90800, Role.Guest, 7);
            Require(!player.Muted && radio.IsGuest && radio.Bookmarked && radio.SeekTarget == null && !radio.CanReplayHistory,
                "guest playback: " + radio.Status);
            Refresh();
            Require(!timeline.TabStop && timeline.AccessibleRole == System.Windows.Forms.AccessibleRole.ProgressBar, "guest panel read-only");
            radio.RequestSeek(dial, 25000);
            Require(!radio.PlayHistoryEntry(radio.History[0]), "guest cannot select");
            radio.ToggleBookmark(); radio.ShowNowPlaying();
            Require(events[^1].Progress?.Station.Contains("RTT 55") == true && radio.Bookmarks.Count == 0, "guest local info");
            await Tick(90900, Role.Guest, 7);
            await VerifyPage("seeks===1 && likes===0");
            await Tick(91000, Role.Guest, 7, stale: true);
            Require(player.Muted && !radio.CanBookmark && !radio.HasFreshFrame && io.ReadInt32(96) == 0, "stale frame closes sound");
            Require(served == 1, "unexpected navigation");
        } finally { radio.Disconnect(); }
    }
}
