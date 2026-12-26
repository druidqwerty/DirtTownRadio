using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DirtRadio;

// Optional, local only: real WebView2, synthetic controls, no media, login, or internet page.
internal static class WebFixture
{
    private const string Site="https://fixture.invalid";
    private const string Markup="""
        <!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'">
        <header><button onclick="selected=900" aria-label="Воспроизведение">Слушать</button></header>
        <section><header class="TrackModal_header__test"><button onclick="selected++" aria-label="Воспроизведение"><span>Слушать</span></button></header></section>
        <section class="PlayerBarDesktopWithBackgroundProgressBar_root__test">
        <a href="/album/81/track/72">Fixture</a>
        <a href="/album/81/track/72" aria-label="Обложка"></a>
        <input type="range" max="1" step="0.01" value="1" aria-label="Управление громкостью">
        <input type="range" max="100" step="0.1" value="10" aria-label="Управление таймкодом">
        <button aria-label="Предыдущая песня" onclick="called='prev-btn:0'">Prev</button>
        <button aria-label="Нравится" aria-pressed="false" onclick="this.setAttribute('aria-pressed',this.getAttribute('aria-pressed')==='true'?'false':'true')">Like</button>
        <button aria-label="Настройки звука">Settings</button></section>
        <button role="option" aria-selected="false" onclick="this.setAttribute('aria-selected','true')">Превосходное</button>
        <script>
        let selected=0; let called=''; let ms=navigator.mediaSession;
        ms.metadata=new MediaMetadata({title:'Fixture',artist:'Test Artist'}); ms.playbackState='playing';
        ms.setPositionState({duration:100,position:10});
        for (let a of ['play','pause','nexttrack','previoustrack','seekto']) ms.setActionHandler(a,e=>called=e.action+':'+(e.seekTime||0));
        </script>
        """;
    public static void Run()
    {
        Exception? fault=null;
        var context=new ApplicationContext();
        Application.Idle+=Start;
        Application.Run(context);
        if(fault!=null) throw fault;
        Console.WriteLine("PASS: offline WebView2 fixture");
        async void Start(object? sender,EventArgs args)
        {
            Application.Idle-=Start;
            try {await Verify().WaitAsync(TimeSpan.FromSeconds(22));}
            catch(Exception e){fault=e;}
            finally {context.ExitThread();}
        }
    }
    private static async Task Verify()
    {
        var folder=Path.Combine(Path.GetTempPath(),"DirtRadio-Tests",Guid.NewGuid().ToString("N"));
        var env=await CoreWebView2Environment.CreateAsync(null,folder,new CoreWebView2EnvironmentOptions("--mute-audio --disable-background-networking"));
        using var form=new Form();using var view=new WebView2();form.Controls.Add(view);_=form.Handle;_=view.Handle;
        await view.EnsureCoreWebView2Async(env);
        var core=view.CoreWebView2;core.IsMuted=true;
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(_,e)=>{
            bool ok=e.Request.Uri==Site+"/album/11/track/22";
            e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(ok?Markup:"")),ok?200:403,ok?"OK":"Denied","Content-Type: text/html; charset=utf-8");
        };
        using var source=new StreamReader(typeof(WebFixture).Assembly.GetManifestResourceStream("DirtRadio.controls.js")!);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(source.ReadToEnd().Replace(Yandex.Origin,Site));
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationCompleted+=(_,e)=>ready.TrySetResult(e.IsSuccess);
        core.Navigate(Site+"/album/11/track/22");
        if(!await ready.Task) throw new Exception("Fixture navigation failed");
        foreach (var expression in new[]{
            "typeof __dtr2==='object'",
            "(()=>{const p=__dtr2.probe();const v=document.querySelector('input[aria-label=\"Управление громкостью\"]').value;return p.Id===72 && p.Title==='Fixture' && p.Artist==='Test Artist' && p.Liked===false && p.AuthRequired===false && p.DesktopBar===true && p.Level===false && v==='1';})()",
            "__dtr2.sample(35).Id===72", "__dtr2.sample(35).Album===81",
            "__dtr2.sample(35).Artist==='Test Artist'", "__dtr2.sample(35).Liked===false", "__dtr2.sample(35).AuthRequired===false",
            "__dtr2.sample(35).Level && __dtr2.sample(35).Page===22 && __dtr2.sample(35).Duration===100000",
            "(()=>{const v=document.querySelector('input[aria-label=\"Управление громкостью\"]');v.value='0.358';const okNear=__dtr2.sample(35).Level===true;v.value='0.50';const rejFar=__dtr2.sample(35).Level===false;const okReadback=__dtr2.sample(35).Level===true;return okNear && rejFar && okReadback;})()",
            "!__dtr2.control('select',22,12,0) && selected===0", "__dtr2.control('select',22,11,0) && selected===1",
            "!__dtr2.control('seek',22,11,100) && called===''", "__dtr2.control('seek',72,81,20123) && called==='seekto:20.123'",
            "__dtr2.control('pause',0,0,0) && called==='pause:0'", "__dtr2.control('start',72,81,0) && called==='play:0'",
            "__dtr2.control('next',72,81,0) && called==='nexttrack:0'", "__dtr2.control('previous',72,81,0) && called==='previoustrack:0'",
            "__dtr2.control('like',72,81,0) && __dtr2.sample(35).Liked===true",
            "__dtr2.control('like',72,81,0) && __dtr2.sample(35).Liked===false",
            "__dtr2.preset('choose') && __dtr2.preset('check')"
        }) if(await core.ExecuteScriptAsync(expression)!="true") throw new Exception("Failed: "+expression);

        // Smooth position interpolation with frozen DOM slider while Observed stays strictly non-interpolated.
        if(await core.ExecuteScriptAsync("(()=>{window.__p1=__dtr2.sample(35);return window.__p1.Observed===10000;})()")!="true")
            throw new Exception("Failed: initial anchor/slider sample");
        await Task.Delay(240);
        if(await core.ExecuteScriptAsync("(()=>{const p2=__dtr2.sample(35);return p2.Observed===10000 && p2.Position>=window.__p1.Position+120 && p2.Position<=window.__p1.Position+1000;})()")!="true")
            throw new Exception("Failed: smooth interpolation with anchor");

        // Diverged DOM slider (25s vs anchor 10s) must use sliderInterp while Observed stays strictly at 25000 ms.
        if(await core.ExecuteScriptAsync("(()=>{const t=document.querySelector('input[aria-label=\"Управление таймкодом\"]');t.value='25';window.__s1=__dtr2.sample(35);return window.__s1.Observed===25000 && window.__s1.Position===25000;})()")!="true")
            throw new Exception("Failed: slider jump baseline");
        await Task.Delay(240);
        if(await core.ExecuteScriptAsync("(()=>{const s2=__dtr2.sample(35);return s2.Observed===25000 && s2.Position>=25120 && s2.Position<=26000;})()")!="true")
            throw new Exception("Failed: pure slider smooth interpolation");

        // Paused state must not interpolate Position.
        if(await core.ExecuteScriptAsync("(()=>{navigator.mediaSession.playbackState='paused';const p=__dtr2.sample(35);navigator.mediaSession.playbackState='playing';return p.Observed===25000 && p.Position===25000;})()")!="true")
            throw new Exception("Failed: paused non-interpolation");

        foreach (var expression in new[]{
            "(()=>{for(const a of document.querySelectorAll('section.PlayerBarDesktopWithBackgroundProgressBar_root__test a')) a.href='https://bad.invalid/track/72';return __dtr2.sample(35).Id===0;})()",
            "(()=>{const d=document.createElement('div');d.className='NavbarDesktopUnauthorizedBar_root__test';d.innerHTML='<button>Войти</button>';document.body.appendChild(d);const unauth=__dtr2.probe().AuthRequired===true;d.remove();const prof=document.createElement('a');prof.href='https://passport.yandex.ru/profile';prof.textContent='Профиль';document.body.appendChild(prof);const loggedIn=__dtr2.probe().AuthRequired===false;prof.remove();return unauth && loggedIn;})()"
        }) if(await core.ExecuteScriptAsync(expression)!="true") throw new Exception("Failed: "+expression);
        if(!core.IsMuted) throw new Exception("Fixture was unmuted");
    }
}
