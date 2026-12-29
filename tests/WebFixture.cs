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
    public static void Run(bool fullRadio, string? screenshotPath)
    {
        Exception? fault=null;
        var context=new ApplicationContext();
        Application.Idle+=Start;
        Application.Run(context);
        if(fault!=null) throw fault;
        Console.WriteLine(fullRadio ? "PASS: offline Radio + shared memory + WebView2, host/relay/guest, no media" : "PASS: offline WebView2 fixture");
        async void Start(object? sender,EventArgs args)
        {
            Application.Idle-=Start;
            try {await (fullRadio ? RadioFixture.Verify(screenshotPath) : Verify()).WaitAsync(TimeSpan.FromSeconds(28));}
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
            "__dtr2.control('pause',0,0,0) && called==='pause:0'", "!__dtr2.control('start',72,81,0) && called==='pause:0'",
            "(ms.playbackState='paused', __dtr2.control('start',72,81,0) && called==='play:0')", "(ms.playbackState='playing', __dtr2.probe().Playing)",
            "__dtr2.control('next',72,81,0) && called==='nexttrack:0'", "__dtr2.control('previous',72,81,0) && called==='previoustrack:0'",
            "__dtr2.control('like',72,81,0) && __dtr2.sample(35).Liked===true",
            "__dtr2.control('like',72,81,0) && __dtr2.sample(35).Liked===false",
            "__dtr2.preset('choose') && __dtr2.preset('check')"
        }) if(await core.ExecuteScriptAsync(expression)!="true") throw new Exception("Failed: "+expression);

        // Run each transition in one JS task (in particular, before the next sample or watchdog tick).
        async Task Scenario(string name, string body)
        {
            string result=await core.ExecuteScriptAsync("""
                (()=>{try {
                  const {probe,control}=__dtr2;
                  const bar=document.querySelector('section.PlayerBarDesktopWithBackgroundProgressBar_root__test');
                  const links=[...bar.querySelectorAll('a')];
                  const song=path=>links.forEach(a=>a.href=path);
                  const check=(ok,message)=>{if(!ok) throw new Error(message);};
                """ + body + "\nreturn true;} catch(e){return String(e);}})()");
            if(result!="true") throw new Exception($"Failed: {name}: {result}");
        }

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

        await Scenario("exact page, visible header and player identities", """
            const card=document.querySelector('header.TrackModal_header__test');
            const choose=()=>control('select',22,11,0);
            const path=href=>history.replaceState(null,'',href);
            card.innerHTML='<a href="/album/11/track/22">Correct</a><div data-test-id="PLAY_BUTTON"><button><span aria-label="Слушать">▶</span></button></div>';
            const button=card.querySelector('button'), link=card.querySelector('a');
            button.onclick=()=>selected++;
            const stale=card.cloneNode(true);
            stale.querySelector('a').href='/album/11/track/23';
            stale.querySelector('button').onclick=()=>selected=900;
            card.before(stale);
            check(choose() && selected===2,'foreign header before verified target');
            stale.querySelector('a').href=link.href;
            check(!choose() && selected===2,'duplicate visible target');
            stale.hidden=true;
            check(choose() && selected===3,'hidden duplicate, nested button');
            button.setAttribute('aria-label','Пауза');
            check(!choose(),'PLAY_BUTTON is now pause');
            button.removeAttribute('aria-label');
            button.firstChild.setAttribute('aria-label','Pause');
            check(!choose(),'nested pause');
            button.firstChild.setAttribute('aria-label','Слушать похожее');
            check(!choose(),'marker cannot override nested unrelated action');
            button.firstChild.setAttribute('aria-label','Слушать');
            button.setAttribute('aria-label','Слушать похожее');
            check(!choose(),'not exact play');
            button.removeAttribute('aria-label');
            button.innerHTML='<span>Слушать</span> похожее';
            check(!choose(),'nested partial text must not trigger a recommendation');
            button.innerHTML='<span>Слушать</span>';
            button.setAttribute('aria-label','Play');
            button.disabled=true;
            check(!choose(),'disabled play');
            button.disabled=false;
            const duplicate=button.cloneNode(true);
            card.append(duplicate);
            check(!choose(),'two matching buttons');
            duplicate.remove();
            for(const href of ['/album/12/track/22','/album/11/track/23','https://bad.invalid/album/11/track/22']) {
              link.href=href;
              check(!choose() && probe().PageAlbum===11,'conflicting header: '+href);
            }
            link.href='/album/11/track/22';
            for(const url of ['/collection','/track/222','/album/12/track/22','/album/11/track/22/more']) {
              path(url);
              check(!choose(),'wrong URL: '+url);
            }
            path('/track/22');
            const p=probe();
            check(p.Page===22 && p.PageAlbum===11 && p.Id===72 && p.Album===81 && choose() && selected===4,'album confirmed only for page');
            stale.hidden=false;
            stale.querySelector('a').href='/album/12/track/22';
            check(!choose() && probe().PageAlbum===0,'ambiguous album on short URL');
            stale.remove();
            link.href='/track/22';
            check(!choose() && probe().PageAlbum===0,'no evidence for album');
            card.insertAdjacentHTML('beforeend','<a href="/album/11">Album</a>');
            check(probe().PageAlbum===11,'matching track and album links');
            song('/track/22');
            check(probe().Id===22 && probe().Album===0 && !control('start',22,11,0),'player cannot inherit album from header');
            song('/album/11/track/22');
            check(!choose() && selected===4,'already selected');
            song('/album/81/track/72');
            path('/album/11/track/22');
            """);

        await Scenario("native play, stale commands and explicit login", """
            const button=document.createElement('button');
            button.innerHTML='<span>Воспроизвести</span>';
            button.onclick=()=>called='native';
            bar.append(button);
            ms.playbackState='paused';
            ms.setActionHandler('play',()=>called='stale');
            called='';
            check(control('start',72,81,0) && called==='native','native play before stale handler');
            called='';
            ms.playbackState='playing';
            check(!control('start',72,81,0) && called==='','session already playing');
            ms.playbackState='none';
            button.setAttribute('aria-label','Пауза');
            button.dataset.testId='PLAY_BUTTON';
            check(probe().Playing && !control('start',72,81,0) && called==='','pause label without session state');
            button.removeAttribute('aria-label');
            button.dataset.testId='PAUSE_BUTTON';
            check(probe().Playing,'pause marker without session state');
            check(!control('pause',22,11,0) && !control('pause',72,11,0) && called==='','stale pause');
            check(control('pause',72,81,0) && called==='pause:0','targeted pause');
            ms.setActionHandler('pause',null);
            check(control('pause',0,0,0) && called==='native','unconditional watchdog pause');
            button.dataset.testId='PLAY_BUTTON';
            check(!probe().Playing,'play is not proof of playback');
            const login=document.createElement('button');
            login.setAttribute('aria-label','Войти');
            login.hidden=true;
            document.body.append(login);
            check(!probe().AuthRequired,'hidden login');
            login.hidden=false;
            const p=probe();
            check(p.Id===72 && p.AuthRequired && !p.Reliable && !control('start',72,81,0) && !control('select',22,11,0),'signed out with old song');
            login.remove();
            button.remove();
            ms.playbackState='playing';
            """);

        await Scenario("track-bound clocks and seek", """
            const t=bar.querySelector('input[aria-label="Управление таймкодом"]');
            const uncertain=()=>{const p=probe();return !p.Reliable && p.Duration===0;};
            const seek=()=>control('seek',73,82,60000);
            called='';
            ms.setPositionState({duration:100,position:25});
            song('/album/81/track/73'); // same title and metadata, within the former 180 ms grace period
            check(!control('seek',73,81,60000) && called==='' && uncertain(),'old ID even before sample');
            ms.setPositionState({duration:200,position:50});
            check(probe().Reliable && probe().Duration===200000 && probe().Observed===50000,'fresh anchor');
            song('/album/82/track/73');
            check(uncertain() && !seek(),'old album');
            ms.setPositionState({duration:200,position:50});
            t.max='125';
            check(uncertain() && !seek() && called==='','incompatible slider and session');
            t.max='100';
            const end=document.createElement('span');
            end.dataset.testId='TIMECODE_TIME_END';
            end.textContent='03:00';
            bar.append(end);
            check(uncertain() && !seek() && called==='','incompatible total and session');
            end.textContent='03:20';
            check(probe().Reliable && seek() && called==='seekto:60','clocks agree again');
            called='';
            const manual=(album,len,at=Date.now(),ttl=250)=>control('seek',73,album,0,len,at,ttl);
            check(!manual(82,199999) && !manual(0,200000) && !called,'host duration and album must match exactly');
            check(!manual(82,200000,Date.now()-250) && !manual(82,200000,Date.now()+2000) &&
              !manual(82,200000,Date.now(),251) && !control('seek',73,82,0,200000) && !called,'expired, future or missing host deadline');
            ms.playbackState='paused';
            check(!manual(82,200000) && !called,'host seek does not resume a paused bar');
            ms.playbackState='playing';
            check(manual(82,200000) && called==='seekto:0','go to start of live song');
            ms.setActionHandler('seekto',null);
            song('/album/82/track/74');
            end.textContent='04:00';
            t.value='0';
            check(!control('seek',74,82,60000,200000,Date.now(),250) && +t.value===0,'host slider length changed during gesture');
            check(control('seek',74,82,60000,240000,Date.now(),250) && +t.value===25,'DOM seek uses current 240 s, not previous 200 s');
            check(!control('seek',74,82,240000) && +t.value===25,'out of range');
            t.max='1'; t.removeAttribute('step'); t.value='0';
            check(!control('seek',74,82,120000,240000,Date.now(),250) && +t.value===0,'do not snap to end of coarse slider');
            t.step='any';
            check(control('seek',74,82,120000,240000,Date.now(),250) && +t.value===0.5,'continuous fractional slider');
            t.max='100'; t.step='0.1'; t.value='25';
            links[0].href='/album/82/track/73';
            check(probe().Id===0 && uncertain() && !control('seek',74,82,60000),'ambiguous player during manual change');
            """);

        foreach (var expression in new[]{
            "(()=>{for(const a of document.querySelectorAll('section.PlayerBarDesktopWithBackgroundProgressBar_root__test a')) a.href='https://bad.invalid/track/72';return __dtr2.sample(35).Id===0;})()",
            "(()=>{const d=document.createElement('div');d.className='NavbarDesktopUnauthorizedBar_root__test';d.innerHTML='<button>Войти</button>';document.body.appendChild(d);const unauth=__dtr2.probe().AuthRequired===true;d.remove();const prof=document.createElement('a');prof.href='https://passport.yandex.ru/profile';prof.textContent='Профиль';document.body.appendChild(prof);const loggedIn=__dtr2.probe().AuthRequired===false;prof.remove();return unauth && loggedIn;})()"
        }) if(await core.ExecuteScriptAsync(expression)!="true") throw new Exception("Failed: "+expression);
        if(!core.IsMuted) throw new Exception("Fixture was unmuted");
    }
}
