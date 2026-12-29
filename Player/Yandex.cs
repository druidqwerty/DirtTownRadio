using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DirtRadio;

// A separate user-authorized library view. No access to the user's other tabs, desktop media sessions,
// passwords, cookies, storage or audio stream. Closing this form also destroys the dedicated player.
internal sealed class Yandex : Form
{
    internal const string Origin="https://music.yandex.ru";
    private readonly WebView2 view=new(){Dock=DockStyle.None,DefaultBackgroundColor=Color.FromArgb(25,29,32)};
    private CoreWebView2? web;
    private bool loaded,startMinimized,normalSizedOnce;
    private int generation;
    private ulong navigationId;
    private long musicNavigationStarted;
    private bool failedMusicPage;
    public bool MusicPageFailed => !IsDisposed && web != null && !AuthPage && !loaded &&
        (failedMusicPage || (musicNavigationStarted != 0 && Environment.TickCount64 - musicNavigationStarted > 15000));
    private Size lastDesktopClient;
    public bool Active => !IsDisposed && web!=null && loaded && Music(web.Source);
    public bool AuthPage => !IsDisposed && web!=null && Uri.TryCreate(web.Source,UriKind.Absolute,out var u) &&
        u.Host is "passport.yandex.ru" or "passport.yandex.com" or "id.yandex.ru" or "oauth.yandex.ru" or "sso.passport.yandex.ru";
    public int Generation=>generation;
    public bool Muted => web?.IsMuted ?? true;
    public bool IsNarrowViewport => !IsDisposed && view.Width > 0 && view.Width / Math.Max(1.0, DeviceDpi / 96.0) < 768.0;
    public event Action? InvalidatedPlayer;
    protected override bool ShowWithoutActivation => startMinimized;

    internal static (Size Client, Size MinSize) ComputeDesktopSizes(int dpi, Rectangle workingArea)
    {
        double scale = Math.Max(1.0, dpi / 96.0);
        int maxW = Math.Max(400, workingArea.Width - 40);
        int maxH = Math.Max(360, workingArea.Height - 60);
        // Keep >= 900 CSS px minimum (Yandex Music desktop layout breakpoint is 768 CSS px).
        int targetW = Math.Min((int)Math.Ceiling(1160 * scale), maxW);
        int targetH = Math.Min((int)Math.Ceiling(720 * scale), maxH);
        int minW = Math.Min((int)Math.Ceiling(900 * scale), maxW);
        int minH = Math.Min((int)Math.Ceiling(520 * scale), maxH);
        return (new Size(targetW, targetH), new Size(minW, minH));
    }

    public Yandex()
    {
        SuspendLayout();
        Text="Dirt Town Radio  /  Яндекс Музыка";
        StartPosition=FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        var (client, minSize) = ComputeDesktopSizes(DeviceDpi, wa);
        ClientSize = client;
        MinimumSize = minSize;
        lastDesktopClient = client;
        view.Bounds = new Rectangle(Point.Empty, client);
        Controls.Add(view);
        Resize+=(_,_)=>{
            if(WindowState!=FormWindowState.Minimized) {
                startMinimized=false;
                if(!normalSizedOnce && IsHandleCreated) ApplyDesktopBounds(resizeIfFirst: true);
                else SyncViewBounds();
            }
        };
        ResumeLayout(false);
    }

    private void SyncViewBounds()
    {
        if (WindowState == FormWindowState.Minimized) return;
        if (ClientSize.Width >= 200 && ClientSize.Height >= 200) {
            lastDesktopClient = ClientSize;
            view.Bounds = ClientRectangle;
        }
    }

    private void ApplyDesktopBounds(bool resizeIfFirst)
    {
        var wa = Screen.FromControl(this).WorkingArea;
        var (client, minSize) = ComputeDesktopSizes(DeviceDpi, wa);
        MinimumSize = minSize;
        if (resizeIfFirst && !normalSizedOnce) {
            lastDesktopClient = client;
            if (WindowState != FormWindowState.Minimized) {
                normalSizedOnce = true;
                ClientSize = client;
                int x = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
                int y = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
                Location = new Point(x, y);
            }
            view.Bounds = new Rectangle(Point.Empty, client);
        } else {
            SyncViewBounds();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDesktopBounds(resizeIfFirst: true);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDesktopBounds(resizeIfFirst: false);
    }

    public void ShowBackground()
    {
        if(IsDisposed) return;
        startMinimized=true;
        if (lastDesktopClient.Width >= 200 && lastDesktopClient.Height >= 200) {
            view.Bounds = new Rectangle(Point.Empty, lastDesktopClient);
        }
        WindowState=FormWindowState.Minimized;
        if(!Visible) Show();
    }
    public void ShowForeground()
    {
        if(IsDisposed) return;
        startMinimized=false;
        if(!Visible) Show();
        WindowState=FormWindowState.Normal;
        if(!normalSizedOnce) ApplyDesktopBounds(resizeIfFirst: true);
        else SyncViewBounds();
        Activate();
    }
    private static bool Trusted(Uri u) => u.Scheme==Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo);
    internal static bool Music(string? url) => Uri.TryCreate(url,UriKind.Absolute,out var u) && Trusted(u) && u.Host=="music.yandex.ru";
    internal static bool Allowed(string? url) => Uri.TryCreate(url,UriKind.Absolute,out var u) && Trusted(u) &&
        u.Host is "music.yandex.ru" or "passport.yandex.ru" or "passport.yandex.com" or "id.yandex.ru" or "oauth.yandex.ru" or "yandex.ru" or "sso.passport.yandex.ru";
    internal static string Page(ulong id,ulong album)
    {
        if(!Track.Ids(id,album)) throw new ArgumentOutOfRangeException(nameof(id));
        return album==0?$"{Origin}/track/{id}":$"{Origin}/album/{album}/track/{id}";
    }
    public async Task InitializeAsync()
    {
        string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DirtTownRadio","Library-v2");
        var options=new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows");
        var env=await CoreWebView2Environment.CreateAsync(null,profile,options);
        if(IsDisposed) return;
        await view.EnsureCoreWebView2Async(env);
        if(IsDisposed) return;
        var core=web=view.CoreWebView2;
        core.IsMuted=true;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.IsStatusBarEnabled=true;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(Allowed(e.Uri) && e.IsUserInitiated) core.Navigate(e.Uri);
        };
        core.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
        core.NavigationStarting+=(_,e)=>{
            if(!Allowed(e.Uri)) {e.Cancel=true;return;}
            navigationId = e.NavigationId;
            failedMusicPage = false;
            musicNavigationStarted = Music(e.Uri) ? Environment.TickCount64 : 0;
            InvalidateDocument();
        };
        core.NavigationCompleted+=(_,e)=>{
            if(IsDisposed || e.NavigationId != navigationId) return;
            failedMusicPage = !e.IsSuccess && musicNavigationStarted != 0;
            musicNavigationStarted = 0;
            loaded=e.IsSuccess && Music(core.Source);
            Text="Dirt Town Radio  /  "+(Uri.TryCreate(core.Source,UriKind.Absolute,out var uri)?uri.Host:"Нет соединения");
        };
        core.ProcessFailed+=(_,_)=>{if(!IsDisposed) BeginInvoke(new Action(Close));};
        using var stream=typeof(Yandex).Assembly.GetManifestResourceStream("DirtRadio.controls.js")!;
        using var reader=new StreamReader(stream);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(reader.ReadToEnd());
        if(!IsDisposed) core.Navigate(Origin+"/collection");
    }
    private void InvalidateDocument()
    {
        loaded=false;++generation;
        if(web!=null) web.IsMuted=true;
        InvalidatedPlayer?.Invoke();
    }
    public void Silence()
    {
        if(web!=null && !IsDisposed && !web.IsMuted) web.IsMuted=true;
    }
    public void AllowSound(int expected)
    {
        if(expected==generation && Active && web!.IsMuted) web.IsMuted=false;
    }
    public void OpenTrack(Frame f) => OpenTrack(f.Song,f.Album);
    public void OpenTrack(ulong id,ulong album)
    {
        if((!Active && !MusicPageFailed) || !Track.Ids(id,album)) return;
        Silence();web!.Navigate(Page(id,album));
    }
    private async Task<string> Control(string expression)
    {
        int epoch=generation;
        if(!Active) return "null";
        string answer=await web!.ExecuteScriptAsync("location.origin==='https://music.yandex.ru' && window.__dtr2 ? window.__dtr2."+expression+" : null").WaitAsync(TimeSpan.FromSeconds(2));
        return !IsDisposed && epoch==generation && Active && answer.Length<=4096 ? answer : "null";
    }
    public async Task<Track?> Read(int volume)
    {
        var raw=await Control($"sample({Math.Clamp(volume,0,100)})");
        return JsonSerializer.Deserialize<Track>(raw);
    }
    public async Task<Track?> Probe()
    {
        var raw=await Control("probe()");
        return JsonSerializer.Deserialize<Track>(raw);
    }
    public async Task<bool> Act(Command action,ulong id,ulong album,long value)
    {
        if(action is not (Command.Start or Command.Select or Command.Pause or Command.Seek or Command.Next or Command.Previous or Command.Like)) return false;
        if(action==Command.Like) {
            if(id!=0 && !Track.Ids(id,album)) return false;
        } else if(action!=Command.Pause && !Track.Ids(id,album)) {
            return false;
        }
        var op=action.ToString().ToLowerInvariant();
        return await Control(FormattableString.Invariant($"control('{op}',{id},{album},{Math.Clamp(value,0,86400000)})"))=="true";
    }
    public async Task<bool> SeekHost(DialSeek seek)
    {
        var t = seek.Track;
        if (!t.IsLeader || !Track.Ids(t.Id, t.Album) || t.Duration is < 1000 or > 86400000 ||
            seek.Position < 0 || seek.Position >= t.Duration) return false;
        long age = Environment.TickCount64 - seek.RequestedAt;
        if (age is < 0 or >= DriveDial.LifetimeMs) return false;
        // ExecuteScriptAsync can outlive WaitAsync. Expire the script in the renderer too.
        long issued = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int ttl = Math.Min(250, DriveDial.LifetimeMs - (int)age);
        return await Control(FormattableString.Invariant($"control('seek',{t.Id},{t.Album},{seek.Position},{t.Duration},{issued},{ttl})")) == "true";
    }
    public async Task<bool> QualityStage(string action)
    {
        if(action is not ("open" or "choose" or "check" or "close")) return false;
        return await Control($"preset('{action}')")=="true";
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try {InvalidateDocument();} catch (Exception) {loaded=false;}
        base.OnFormClosing(e);
    }
}
