(() => {
  let port, video, last = '', sent = 0, timer;
  const events = ['playing','pause','ended','seeked','loadedmetadata','durationchange','emptied','ratechange','waiting'];
  const youtube = location.hostname === 'music.youtube.com';
  const spotify = location.hostname === 'open.spotify.com';
  const controls = spotify ? {
    toggle:'[data-testid="control-button-playpause"]',next:'[data-testid="control-button-skip-forward"]',
    prev:'[data-testid="control-button-skip-back"]',seek:'[data-testid="playback-progressbar"]'
  } : {
    toggle:'[data-test-id="PLAY_BUTTON"], button[aria-label*="пауз" i],button[aria-label*="Воспроизвести"],button[aria-label="Play"],button[aria-label="Pause"], .player-controls__btn_play',
    next:'[data-test-id="NEXT_BUTTON"],button[aria-label*="Следующ"],button[aria-label*="Next"],.player-controls__btn_next',
    prev:'[data-test-id="PREVIOUS_BUTTON"],button[aria-label*="Предыдущ"],button[aria-label*="Previous"],.player-controls__btn_prev',
    seek:'[class*="ProgressBar"] input[type="range"],[class*="ProgressBar"] [role="slider"],.progress__bar'
  };
  const root = () => document.querySelector(spotify ? '[data-testid="now-playing-bar"],footer' :
    '[data-test-id="PLAYERBAR"],[class*="PlayerBar_root"],.player-controls') || (spotify ? document : null);
  const control = key => root()?.querySelector(controls[key]);
  const seconds = t => /^\d+(:\d+){1,2}$/.test(t) ? t.split(':').reduce((n,x)=>n*60+Number(x),0) : 0;
  function webState() {
    const meta = navigator.mediaSession?.metadata;
    const bar = root();
    const read = sel => bar?.querySelector(sel)?.textContent?.trim() || '';
    const title = read(spotify ? '[data-testid="context-item-link"],[data-testid="nowplaying-track-link"]' :
      '[class*="Meta_title"],[class*="MetaTitle"],.track__title') || meta?.title || '';
    const artist = read(spotify ? '[data-testid="context-item-info-artist"],[data-testid="context-item-info-subtitles"]' :
      'a[href*="/artist/"],.d-artists') || meta?.artist || '';
    const cover = bar?.querySelector('img[src]')?.src || meta?.artwork?.[0]?.src || '';
    const toggle = control('toggle');
    const label = toggle?.getAttribute('aria-label') || toggle?.title || '';
    const times = !spotify && bar ? Array.from(bar.querySelectorAll('time,span')).map(n=>n.textContent.trim()).filter(t=>/^\d+(:\d+){1,2}$/.test(t)) : [];
    const position = seconds(read('[data-testid="playback-position"],[class*="ProgressBar_position"],.progress__left')) || seconds(times[0]);
    const duration = seconds(read('[data-testid="playback-duration"],[class*="ProgressBar_duration"],.progress__right')) || seconds(times[1]);
    return {title:title.slice(0,320),artist:artist.slice(0,240),cover:cover.startsWith('https://') ? cover.slice(0,2048) : '',
      playing: !!title && (/pause|пауз/i.test(label) || (!/play|воспроиз/i.test(label) &&
        (navigator.mediaSession?.playbackState === 'playing' || !!video && !video.paused && !video.ended))),
      position:position || video?.currentTime || 0,
      duration:duration || (Number.isFinite(video?.duration) ? video.duration : 0),rate:video?.playbackRate || 1};
  }
  function update(force = false) {
    const player = !youtube ? document.querySelector('audio') : document.querySelector('ytmusic-player video') || document.querySelector('#movie_player video')
      || document.querySelector('video.html5-main-video') || document.querySelector('video, audio');
    if (player !== video) {
      for (const event of events) {
        video?.removeEventListener(event, changed);
        player?.addEventListener(event, changed);
      }
      video = player;
    }
    if (!youtube) return publish(webState(),force);
    const bar = document.querySelector('ytmusic-player-bar');
    const read = sel => bar?.querySelector(sel)?.textContent?.trim() || '';
    const title = read('.content-info-wrapper .title') || read('.title') || document.title.replace(/\s*[-–—]\s*YouTube Music$/, '');
    const artist = read('.byline a') || read('.byline').split(/[•·]/)[0].trim();
    const cover = bar?.querySelector('img.image, .thumbnail-image img')?.src || bar?.querySelector('img')?.src || '';
    const state = {
      title: video && title !== 'YouTube Music' ? title.slice(0,320) : '',
      artist: artist.slice(0,240), cover: cover.startsWith('https://') ? cover.slice(0,2048) : '',
      playing: !!video && !video.paused && !video.ended && video.readyState >= 3,
      duration: Number.isFinite(video?.duration) ? video.duration : 0,
      position: video?.currentTime || 0, rate: video?.playbackRate || 1
    };
    publish(state,force);
  }
  function publish(state,force) {
    const signature = JSON.stringify({...state,position:0});
    const now = Date.now();
    if (port && (force || signature !== last || now-sent > (state.playing ? 4000 : 15000))) {
      last = signature; sent = now;
      try { port.postMessage(state); } catch {}
    }
  }
  function changed() { update(true); }
  function attach() {
    if (!chrome.runtime?.id) return;
    port = chrome.runtime.connect({name:'ostrovok'});
    port.onDisconnect.addListener(() => {
      port = null;
      clearInterval(timer);
      if (chrome.runtime?.id) setTimeout(attach, 2500);
    });
    port.onMessage.addListener(cmd => {
      if (cmd.action === 'refresh') return changed();
      if (!youtube) {
        if (['next','prev','toggle'].includes(cmd.action)) {
          const btn = control(cmd.action);
          if (btn) { btn.click(); setTimeout(changed,250); return; }
        }
        if (cmd.action === 'seek' && Number.isFinite(cmd.seconds)) {
          const seek = control('seek'), duration = webState().duration;
          if (seek && duration && (!video || spotify)) {
            const box = seek.getBoundingClientRect();
            const x = box.left + box.width * Math.max(0,Math.min(1,cmd.seconds/duration));
            for (const type of ['mousedown','mouseup','click'])
              seek.dispatchEvent(new MouseEvent(type,{bubbles:true,clientX:x,clientY:box.top+box.height/2}));
            setTimeout(changed,250);
            return;
          }
        }
        if (cmd.action === 'next' || cmd.action === 'prev') return;
      }
      if (!video) return;
      if (cmd.action === 'toggle') {
        if (video.paused) video.play().catch(()=>{}); else video.pause();
      } else if (cmd.action === 'seek' && Number.isFinite(cmd.seconds) && Number.isFinite(video.duration)) {
        video.currentTime = Math.max(0, Math.min(cmd.seconds, video.duration));
      } else if (cmd.action === 'next' || cmd.action === 'prev') {
        document.querySelector('ytmusic-player-bar .' + (cmd.action === 'next' ? 'next-button' : 'previous-button'))?.click();
      }
    });
    changed();
    timer = setInterval(update, 1600);
  }
  attach();
})();
