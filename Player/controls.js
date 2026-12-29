// Official player controls in the radio's own view. No network, storage or account API.
(() => {
  'use strict';
  if (window !== window.top || location.origin !== 'https://music.yandex.ru' || window.__dtr2) return;
  const select = (el, css) => el?.querySelector(css);
  const bars='[data-test-id="PLAYERBAR_DESKTOP"], [class*="PlayerBarDesktopWithBackgroundProgressBar_root__"], [class*="PlayerBarDesktop_root__"]';
  const headers='[class*="TrackModal_header__"], [class*="TrackPage_header__"], [data-test-id="TRACK_PAGE"] header, [class*="TrackPage_root__"] header';
  function bar() {
    // Some layouts nest both desktop wrappers. Never mix two different players during a transition.
    const roots=[...document.querySelectorAll(bars)].filter(visible);
    return roots.length && roots.every(r=>roots[0].contains(r)) ? roots[0] : null;
  }
  const item = (href,allowAlbum=false) => {
    try {
      const u=new URL(href,location.origin);
      if (u.origin!==location.origin || u.username || u.password) return null;
      const m=/^\/(?:album\/([1-9]\d{0,11})\/)?track\/([1-9]\d{0,11})\/?$/.exec(u.pathname);
      if(m) return {Id:Number(m[2]),Album:Number(m[1]||0)};
      const album=allowAlbum && /^\/album\/([1-9]\d{0,11})\/?$/.exec(u.pathname);
      return album ? {Id:0,Album:Number(album[1])} : null;
    } catch {return null;}
  };
  function trackCard(page) {
    if(!page) return null;
    const cards=[...document.querySelectorAll(headers)].filter(visible);
    let found=null;
    for(const header of cards) {
      let album=page.Album, linked=false, conflict=false;
      for(const a of header.querySelectorAll('a[href*="/track/"],a[href*="/album/"]')) {
        const ref=item(a.href,true);
        if(!ref || (ref.Id && ref.Id!==page.Id) || (album && ref.Album && ref.Album!==album)) {conflict=true;break;}
        if(ref.Id) linked=true;
        if(ref.Album) album=ref.Album;
      }
      // A single canonical track header can omit a self-link. With overlapping cards require a positive track match.
      if(conflict || (!linked && cards.length!==1)) continue;
      if(found) return null;
      found={header,Album:album};
    }
    return found;
  }
  function current(root) {
    let song=null;
    for (const a of root?.querySelectorAll('a[href*="/track/"]') || []) {
      const key=item(a.href);
      if (!key) return null;
      if (song && (song.Id!==key.Id || (song.Album && key.Album && song.Album!==key.Album))) return null;
      const title=(a.textContent || a.getAttribute('title') || '').trim().slice(0,150);
      song={Id:key.Id,Album:key.Album || song?.Album || 0,Title:title || song?.Title || ''};
    }
    return song;
  }
  const session=navigator.mediaSession;
  const actions=new Map();
  const songKey=song=>song ? `${song.Id}:${song.Album}` : '';
  let anchor=null, lastCall=0, leased=false, pausedAt=0, sliderMark=null;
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
        const rate=Number.isFinite(s?.playbackRate) && s.playbackRate>0 ? s.playbackRate : 1;
        // Bind at the event, not at the next sample: even a very recent event may belong to the previous ID.
        const key=songKey(current(bar()));
        anchor=key && Number.isFinite(p) && Number.isFinite(d) && p>=0 && p<=d && d>0 && d<=86400 ?
          {key,p,d,rate,at:performance.now(),title:session.metadata?.title || ''} : null;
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
    if(!el || el.closest('[hidden],[inert],[aria-hidden="true"]') || !el.getClientRects().length) return false;
    return el.checkVisibility ? el.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}) : getComputedStyle(el).visibility==='visible';
  }
  function press(button) {
    if(!button || button.disabled || button.closest('[aria-disabled="true"],:disabled')) return false;
    button.click();return true;
  }
  const playLabel=/^(Слушать|Воспроизведение|Воспроизвести|Продолжить|Play|Listen|Resume)$/i;
  const pauseLabel=/^(Пауза|Поставить на паузу|Приостановить(?: воспроизведение)?|Pause(?: playback)?)$/i;
  function transport(root) {
    const plays=[],pauses=[];
    let active=!!root && (root.matches('[data-state="playing"],[data-playing="true"]') ||
      [...root.querySelectorAll('[data-test-id="PAUSE_BUTTON"]')].some(visible));
    for(const b of root?.querySelectorAll('button,[role="button"]:not(button *)') || []) {
      if(b.closest('a[href]') || b.querySelector('button') || !visible(b)) continue;
      const wrapper=b.closest('[data-test-id="PLAY_BUTTON"],[data-test-id="PAUSE_BUTTON"]');
      const nodes=[b,...b.querySelectorAll('[aria-label],[title],[data-test-id],span,svg title')];
      if(wrapper && wrapper!==b) nodes.push(wrapper);
      const labels=nodes.flatMap(el=>[el.getAttribute('aria-label')?.trim(),el.getAttribute('title')?.trim()]).filter(Boolean);
      const text=nodes.map(el=>el.textContent.trim());
      const pause=nodes.some(el=>el.dataset.testId==='PAUSE_BUTTON') || [...labels,...text].some(s=>pauseLabel.test(s));
      // A test marker alone is enough for an unlabelled icon, never for a differently labelled action.
      const play=labels.length ? labels.every(s=>playLabel.test(s)) : playLabel.test(b.textContent.trim()) ||
        (nodes.some(el=>el.dataset.testId==='PLAY_BUTTON') && !/\p{L}/u.test(b.textContent));
      if(pause || (play && b.matches('[aria-pressed="true"],[data-state="playing"],[data-playing="true"]'))) {
        active=true;
        if(pause && labels.every(s=>pauseLabel.test(s))) pauses.push(b);
      } else if(play) plays.push(b);
    }
    return {active,play:!active && plays.length===1 ? plays[0] : null,pause:pauses.length===1 ? pauses[0] : null};
  }
  const isPlaying=root=>session?.playbackState==='playing' || (session?.playbackState!=='paused' && transport(root).active);
  const likeButton = (root) => select(root, 'button[aria-label="Нравится"], button[aria-label="Like"], [data-test-id="LIKE_BUTTON"]');
  function authRequired() {
    // A signed-out shell can still display the last song. Check all explicit login controls, including icon buttons.
    const explicit=document.querySelectorAll('[data-test-id="UNAUTHORIZED_BUTTON"], [class*="UnauthorizedBar_root__"], [class*="unauthorizedBar__"], button[data-test-id*="LOGIN"], a[data-test-id*="LOGIN"], a[href*="passport.yandex.ru/auth"], a[href*="passport.yandex.com/auth"], a[href*="id.yandex.ru/auth"]');
    if([...explicit].some(visible)) return true;
    const login=/^(Войти|Sign in|Log in)$/i;
    for(const el of document.querySelectorAll('a,button,[role="button"]')) {
      if((login.test(el.textContent.trim()) || login.test(el.getAttribute('aria-label')?.trim())) &&
         !el.matches('a[href*="/track/"]') && visible(el)) return true;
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
    const volume=knob(root,'CHANGE_VOLUME_SLIDER') || select(root,'input[type=range][aria-label="Управление громкостью"],input[type=range][class*="ChangeVolume_slider__"],input[type=range][aria-label*="volume" i]');
    if (!Number.isInteger(percent) || percent<0 || percent>100 || !volume || ![1,100].includes(+volume.max) || +volume.min!==0) return false;
    const wanted=percent*(+volume.max)/100;
    if(Math.abs(+volume.value-wanted)<0.015*(+volume.max)) return true;
    setRange(volume,wanted);return false; // require read-back on another tick
  }
  // Sample and seek must agree on the song, the duration and the slider's units. Never treat 100% as 100 seconds.
  function clock(root,key,playing,now) {
    if(anchor && (anchor.key!==key || anchor.title!==(session.metadata?.title||''))) anchor=null;
    if(!key) return null;
    const slider=timeline(root),max=Number(slider?.max);
    const end=select(root,'[data-test-id="TIMECODE_TIME_END"]')?.textContent?.trim() || '';
    const total=/^\d{1,2}:[0-5]\d(?::[0-5]\d)?$/.test(end) ? end.split(':').reduce((s,n)=>s*60+Number(n),0) : 0;
    const relative=max===1 || max===100;
    const duration=anchor?.d || total || (!relative && max>1 ? max : 0);
    if(!duration || duration>86400 || (total && Math.abs(total-duration)>=1.1)) return null;
    if(slider && (!(max>0) || !(+slider.value>=0 && +slider.value<=max) ||
        (!relative && Math.abs(max-duration)>=1.1 && Math.abs(max-duration*1000)>=1100))) return null;
    const source=anchor && (!playing || anchor.at>=pausedAt) ? anchor : null;
    if(!slider && (!source || (playing && now-source.at>=2500))) return null;
    return {duration,slider,source};
  }
  function read(percent) {
    const root=bar(),page=item(location.href),song=current(root);
    const now=performance.now(),key=songKey(song),playing=isPlaying(root);
    if(!playing) pausedAt=now;
    const time=clock(root,key,playing,now);
    const {duration=0,slider,source}=time || {};
    let position=0,observed=0;
    if(!playing || !slider) sliderMark=null;
    if(source) {
      observed=source.p;
      position=Math.min(duration,source.p+(playing ? (now-source.at)/1000*source.rate : 0));
    }
    if(slider) {
      observed=+slider.value/+slider.max*duration;
      if(playing && (sliderMark?.key!==key || Math.abs(observed-sliderMark.sec)>0.001)) {
        sliderMark={key,sec:observed,at:now};
      }
      const age=sliderMark ? now-sliderMark.at : 0;
      const interpolated=Math.min(duration,observed+(age<2200 ? age/1000 : 0));
      if(!source || Math.abs(position-interpolated)>1.5) position=interpolated;
    }
    const artist=(session?.metadata?.artist || '').trim().slice(0,150);
    const liked=likeButton(root)?.getAttribute('aria-pressed')==='true';
    const auth=authRequired();
    return {Id:song?.Id||0,Album:song?.Album||0,Title:song?.Title || session?.metadata?.title?.slice(0,150) || '',
      Artist:artist,Liked:liked,AuthRequired:auth,DesktopBar:!!root,
      Position:Math.round(position*1000),Duration:Math.round(duration*1000),Playing:playing,Reliable:!!time && !auth,
      Page:page?.Id||0,PageAlbum:page?.Album||trackCard(page)?.Album||0,Ready:document.readyState!=='loading' && !!(root || select(document,'main,[data-test-id="TRACK_PAGE"]') || location.pathname.startsWith('/collection')),
      Level:percent<0 || auth ? false : level(root,percent),Superb:superb,Observed:Math.round(observed*1000)};
  }
  function control(op,id=0,album=0,value,hostDuration,issued,ttl) {
    const root=bar(),song=current(root);
    const match=x=>x && x.Id===id && (!album || x.Album===album);
    if(op==='pause') {
      if(id && !match(song)) return false;
      return invoke('pause') || press(transport(root).pause);
    }
    if(authRequired()) return false;
    if(op==='like') {
      if(id && !match(song)) return false;
      const btn=likeButton(root);
      return !!btn && !btn.disabled && press(btn);
    }
    if(op==='select') {
      const page=item(location.href);
      if(!id || page?.Id!==id || (album && page.Album && album!==page.Album) || match(song)) return false;
      const card=trackCard(page);
      if(!card || (album && card.Album!==album)) return false;
      return press(transport(card.header).play);
    }
    if(!id || !match(song)) return false;
    if(op==='next') return invoke('nexttrack') || press(select(root,'button[aria-label="Следующая песня"],button[aria-label="Next song"],button[aria-label="Следующий трек"],button[aria-label="Next track"]'));
    if(op==='previous') return invoke('previoustrack') || press(select(root,'button[aria-label="Предыдущая песня"],button[aria-label="Previous song"],button[aria-label="Предыдущий трек"],button[aria-label="Previous track"]'));
    if(op==='start') {
      const buttons=transport(root);
      if(session?.playbackState==='playing' || buttons.active) return false;
      // An old play handler can still be registered after navigation. Prefer the current player's own play control.
      return buttons.play ? press(buttons.play) : session?.playbackState==='paused' && invoke('play');
    }
    if(op==='seek' && Number.isInteger(value) && value>=0 && value<86400000) {
      const playing=isPlaying(root);
      const time=clock(root,songKey(song),playing,performance.now());
      if(!time || value>=time.duration*1000) return false;
      // A manual host gesture is bound to the exact live recording, including a zero album.
      // The page may have paused or changed since the last native sample.
      if(hostDuration!==undefined) {
        const age=Date.now()-issued;
        if(!playing || song.Album!==album || !Number.isInteger(hostDuration) ||
            hostDuration!==Math.round(time.duration*1000) || !Number.isSafeInteger(issued) ||
            !Number.isInteger(ttl) || ttl<1 || ttl>250 || age<0 || age>=ttl) return false;
      }
      if(invoke('seekto',{seekTime:value/1000,fastSeek:false})) return true;
      if(!time.slider || Number(time.slider.min)!==0) return false;
      const max=Number(time.slider.max), target=value/1000/time.duration*max;
      // A normalized slider with a missing step snaps to 0 or 1. Reject obviously
      // coarse controls rather than skipping to the next song from the middle.
      const step=time.slider.step==='any' ? 0 : Number(time.slider.step || 1);
      const rounded=step===0 ? target : Math.round(target/step)*step;
      if(!Number.isFinite(rounded) || rounded>=max || Math.abs(rounded-target)/max*time.duration>1) return false;
      return setRange(time.slider,target);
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
