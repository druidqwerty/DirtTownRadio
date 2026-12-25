// Official player controls in the radio's own view. No network, storage or account API.
(() => {
  'use strict';
  if (window !== window.top || location.origin !== 'https://music.yandex.ru' || window.__dtr2) return;
  const select = (el, css) => el?.querySelector(css);
  const bar = () => select(document,'[data-test-id="PLAYERBAR_DESKTOP"], [class*="PlayerBarDesktopWithBackgroundProgressBar_root__"], [class*="PlayerBarDesktop_root__"]');
  const item = (href) => {
    try {
      const u=new URL(href,location.origin);
      if (u.origin!==location.origin) return null;
      const m=/^\/(?:album\/([1-9]\d{0,11})\/)?track\/([1-9]\d{0,11})\/?$/.exec(u.pathname);
      return m ? {Id:Number(m[2]),Album:Number(m[1]||0)} : null;
    } catch {return null;}
  };
  function current(root) {
    let song=null;
    for (const a of root?.querySelectorAll('a[href*="/track/"]') || []) {
      const key=item(a.getAttribute('href'));
      if (!key) continue;
      if (song && (song.Id!==key.Id || (song.Album && key.Album && song.Album!==key.Album))) return null;
      song={...key,Title:(a.textContent || a.getAttribute('title') || '').trim().slice(0,150)};
    }
    return song;
  }
  const session=navigator.mediaSession;
  const actions=new Map();
  let anchor=null, lastCall=0, leased=false, identity='', seenAt=0;
  // Observe only the standard Media Session timeline and reuse the actions the player itself enables.
  if(session) {
    const setAction=session.setActionHandler.bind(session);
    session.setActionHandler=(type,callback)=>{
      setAction(type,callback);
      if (['play','pause','seekto','nexttrack','previoustrack'].includes(type)) {
        if (typeof callback==='function') actions.set(type,callback); else actions.delete(type);
      }
    };
    if(session.setPositionState) {
      const setPosition=session.setPositionState.bind(session);
      session.setPositionState=(s)=>{
        setPosition(s);
        const p=s?.position,d=s?.duration;
        anchor=Number.isFinite(p) && Number.isFinite(d) && p>=0 && p<=d && d>0 && d<=86400 ?
          {p,d,at:performance.now(),title:session.metadata?.title || ''} : null;
      };
    }
  }
  function invoke(type,params={}) {
    const cb=actions.get(type);
    if(!cb) return false;
    const result=cb({action:type,...params});
    if(result && typeof result.catch==='function') result.catch(()=>{});
    return true;
  }
  function visible(el) {
    return !!el && (el.offsetParent !== null || el.getClientRects().length > 0);
  }
  function press(button) {
    if(!button || button.disabled || button.getAttribute('aria-disabled')==='true') return false;
    button.click();return true;
  }
  const likeButton = (root) => select(root, 'button[aria-label="Нравится"], button[aria-label="Like"], [data-test-id="LIKE_BUTTON"]');
  function authRequired(root, song) {
    if (song?.Id || document.readyState === 'loading') return false;
    const explicit = select(document, '[data-test-id="UNAUTHORIZED_BUTTON"], a[href*="passport.yandex."], button[data-test-id*="LOGIN"], a[data-test-id*="LOGIN"]');
    if (explicit && visible(explicit)) return true;
    if (!root) {
      const btn = [...document.querySelectorAll('a,button')].find(el => visible(el) && /^(Войти|Sign in|Log in)$/i.test((el.textContent || '').trim()));
      if (btn) return true;
    }
    return false;
  }
  function knob(root,id) {
    const s=select(root,`[data-test-id="${id}"]`);
    return s?.matches('input[type=range]') ? s : select(s,'input[type=range]');
  }
  const timeline=root=>knob(root,'TIMECODE_SLIDER') || knob(root,'VIBE_PLAYERBAR_TIMECODE_SLIDER') ||
    select(root,'input[type=range][aria-label="Управление таймкодом"],input[type=range][class*="ChangeTimecodeBackground_slider__"]');
  function setRange(input,value) {
    if(!input || input.disabled || !Number.isFinite(value) || value<Number(input.min) || value>Number(input.max)) return false;
    const set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value')?.set;
    if(!set) return false;
    set.call(input,String(value));
    for(const name of ['input','change']) input.dispatchEvent(new Event(name,{bubbles:true}));
    return true;
  }
  function level(root,percent) {
    const volume=knob(root,'CHANGE_VOLUME_SLIDER') || select(root,'input[type=range][aria-label="Управление громкостью"],input[type=range][aria-label*="volume" i]');
    if (!Number.isInteger(percent) || percent<0 || percent>100 || !volume || ![1,100].includes(+volume.max) || +volume.min!==0) return false;
    const wanted=percent*(+volume.max)/100;
    if(Math.abs(+volume.value-wanted)<0.001) return true;
    setRange(volume,wanted);return false; // require read-back on another tick
  }
  function read(percent) {
    const root=bar(),page=item(location.href),song=current(root);
    const now=performance.now(),key=`${song?.Id}:${song?.Album}`;
    if(key!==identity) { identity=key;seenAt=now; }
    const playing=session?.playbackState==='playing';
    let position=0,duration=0,reliable=false,observed=0;
    if(anchor && anchor.at>=seenAt-180 && anchor.title===(session.metadata?.title||'')) {
      const age=now-anchor.at;
      duration=anchor.d;observed=anchor.p;
      position=anchor.p+(playing ? Math.min(1100,Math.max(0,age))/1000:0);
      reliable=age>=0 && (!playing || age<1150);
    }
    const slider=timeline(root);
    const end=select(root,'[data-test-id="TIMECODE_TIME_END"]')?.textContent?.trim() || '';
    const total=/^\d{1,2}:\d\d(?::\d\d)?$/.test(end) ? end.split(':').reduce((s,n)=>s*60+Number(n),0) : 0;
    if(!duration && total>1) duration=total;
    if(!duration && +slider?.max>1 && +slider.max!==100 && +slider.max<=86400) duration=+slider.max;
    if(slider && duration>0 && +slider.max>0 && +slider.value>=0 && +slider.value<=+slider.max) {
      const max=+slider.max;
      if (Math.abs(max-duration)<1.1 || max===1 || max===100 || Math.abs(max-duration*1000)<1100) {
        const seconds=+slider.value/max*duration;
        if(!reliable || Math.abs(seconds-position)>1.1) {position=seconds;observed=seconds;}
        reliable=true;
      }
    }
    const artist=(session?.metadata?.artist || '').trim().slice(0,150);
    const liked=likeButton(root)?.getAttribute('aria-pressed')==='true';
    const auth=authRequired(root,song);
    return {Id:song?.Id||0,Album:song?.Album||0,Title:song?.Title || session?.metadata?.title?.slice(0,150) || '',
      Artist:artist,Liked:liked,AuthRequired:auth,
      Position:Math.round(position*1000),Duration:Math.round(duration*1000),Playing:playing,Reliable:reliable && !!song,
      Page:page?.Id||0,PageAlbum:page?.Album||0,Ready:document.readyState!=='loading' && !!(root || select(document,'main,[data-test-id="TRACK_PAGE"]') || location.pathname.startsWith('/collection')),
      Level:percent<0 ? false : level(root,percent),Superb:superb,Observed:Math.round(observed*1000)};
  }
  function control(op,id,album,value) {
    const root=bar(),song=current(root),page=item(location.href);
    const match=x=>x && x.Id===id && (!album || x.Album===album);
    if(op==='pause') return invoke('pause') || press(select(root,'[data-test-id="PAUSE_BUTTON"],button[aria-label="Пауза"]'));
    if(op==='like') {
      if(id && !match(song)) return false;
      const btn=likeButton(root);
      return !!btn && !btn.disabled && press(btn);
    }
    if(op==='select') {
      if(!match(page) || !id || match(song)) return false;
      const header=select(document,'header[class*="TrackModal_header__"], [data-test-id="TRACK_PAGE"] header, [class*="TrackPage_root__"] header');
      const button=select(header,'[data-test-id="PLAY_BUTTON"],button[aria-label="Слушать"],button[aria-label="Воспроизведение"],button[aria-label="Play"]') ||
        [...(header?.querySelectorAll('button') || [])].find(b=>/^(Слушать|Play|Listen)$/i.test(b.textContent.trim()));
      return visible(button) && press(button);
    }
    if(!id || !match(song)) return false;
    if(op==='next') return invoke('nexttrack') || press(select(root,'button[aria-label="Следующая песня"],button[aria-label="Next song"],button[aria-label="Следующий трек"],button[aria-label="Next track"]'));
    if(op==='previous') return invoke('previoustrack') || press(select(root,'button[aria-label="Предыдущая песня"],button[aria-label="Previous song"],button[aria-label="Предыдущий трек"],button[aria-label="Previous track"]'));
    if(op==='start') return invoke('play') || press(select(root,'[data-test-id="PLAY_BUTTON"],button[aria-label="Воспроизведение"],button[aria-label="Воспроизвести"]'));
    if(op==='seek' && Number.isInteger(value) && value>=0 && value<86400000) {
      if(invoke('seekto',{seekTime:value/1000,fastSeek:false})) return true;
      const slider=timeline(root), d=anchor?.d || Number(slider?.max);
      return !!slider && d>0 && setRange(slider,value/1000/d*Number(slider.max));
    }
    return false;
  }
  let superb=false;
  const quality=()=>{
    const options=[...document.querySelectorAll('[role=option]')].filter(x=>/^(Превосходное|Superb)(?:\s|$|Музыка|Music)/i.test(x.textContent.trim()));
    const choice=options.length===1?options[0]:null;
    if(!choice) return 'missing';
    if(choice.getAttribute('aria-selected')==='true') {superb=true;return 'confirmed';}
    return 'available';
  };
  function preset(stage) {
    const button=select(bar(),'[data-test-id="SOUND_QUALITY_BUTTON"],button[aria-label="Настройки звука"],button[aria-label="Sound settings"]');
    if(stage==='open') return !!button && (quality()!=='missing' || press(button));
    if(stage==='check') return quality()==='confirmed';
    if(stage==='close') return quality()!=='missing' && press(button);
    if(stage!=='choose' || !button || quality()!=='available') return false;
    return press([...document.querySelectorAll('[role=option]')].find(x=>/^(Превосходное|Superb)/i.test(x.textContent.trim())));
  }
  // The browser view is also muted natively between authorizations. Stop if the controller disappears.
  setInterval(()=>{
    if(leased && performance.now()-lastCall>1500) {leased=false;control('pause');}
  },300);
  Object.defineProperty(window,'__dtr2',{value:{
    sample(percent){lastCall=performance.now();leased=true;return read(percent);},
    probe(){return read(-1);},
    control,preset
  }});
})();
