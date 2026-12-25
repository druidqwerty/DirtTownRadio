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
    private readonly WebView2 view=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(25,29,32)};
    private CoreWebView2? web;
    private bool loaded,startMinimized;
    private int generation;
    public bool Active => !IsDisposed && web!=null && loaded && Music(web.Source);
    public bool AuthPage => !IsDisposed && web!=null && Uri.TryCreate(web.Source,UriKind.Absolute,out var u) &&
        u.Host is "passport.yandex.ru" or "passport.yandex.com" or "id.yandex.ru" or "oauth.yandex.ru" or "sso.passport.yandex.ru";
    public int Generation=>generation;
    public bool Muted => web?.IsMuted ?? true;
    public event Action? InvalidatedPlayer;
    protected override bool ShowWithoutActivation => startMinimized;
    public Yandex()
    {
        Text="Dirt Town Radio  /  Яндекс Музыка"; ClientSize=new Size(1150,735);
        StartPosition=FormStartPosition.CenterScreen; MinimumSize=new Size(730,510);
        Controls.Add(view);
        Resize+=(_,_)=>{if(WindowState!=FormWindowState.Minimized) startMinimized=false;};
    }
    public void ShowBackground()
    {
        if(IsDisposed) return;
        startMinimized=true;
        WindowState=FormWindowState.Minimized;
        if(!Visible) Show();
    }
    public void ShowForeground()
    {
        if(IsDisposed) return;
        startMinimized=false;
        if(!Visible) Show();
        WindowState=FormWindowState.Normal;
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
            InvalidateDocument();
        };
        core.NavigationCompleted+=(_,e)=>{
            if(IsDisposed) return;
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
        if(!Active || !Track.Ids(id,album)) return;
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
