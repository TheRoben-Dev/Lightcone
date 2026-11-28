<script lang="ts">
  // The player. Safari plays the server's stream natively (hls.js elsewhere); Lightcone draws its own
  // controls and gestures on top. Styled subtitles render with libass (JASSUB) or the PGS renderer,
  // so nothing is burned in. Picture in Picture and AirPlay come from Safari itself.
  import { onMount } from 'svelte';
  import Hls from 'hls.js';
  import JASSUB from 'jassub';
  import jassubWorker from 'jassub/dist/jassub-worker.js?url';
  import jassubWasm from 'jassub/dist/jassub-worker.wasm?url';
  import jassubModern from 'jassub/dist/jassub-worker-modern.wasm?url';
  import jassubFont from 'jassub/dist/default.woff2?url';
  import { PgsRenderer } from 'libpgs';
  import pgsWorker from 'libpgs/dist/libpgs.worker.js?url';
  import { api, deviceCaps, fmtTime, type Item, type PlayResponse, type Marker } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';
  import ProjectorIntro from '../components/ProjectorIntro.svelte';

  let { id, startAt }: { id: string; startAt: number | null } = $props();

  let video: HTMLVideoElement;
  let stage: HTMLDivElement;
  let item = $state<Item | null>(null);
  let nextEp = $state<Item | null>(null);
  let res = $state<PlayResponse | null>(null);
  let error = $state('');
  let loading = $state(true);
  let paused = $state(true);
  let local = $state(0); // video.currentTime
  let buffered = $state(0);
  let controls = $state(true);
  let fill = $state(false);
  let scrubbing = $state<number | null>(null);
  let ripple = $state<{ side: 'left' | 'right'; text: string; id: number } | null>(null);
  let sheet = $state<'' | 'audio' | 'subs'>('');
  let subIndex = $state<number | null>(null);
  let upNext = $state<number | null>(null);
  let airplay = $state(false);
  let pipOk = $state(false);
  // The projector intro runs while the stream starts (Settings > Playback; off with reduce motion).
  let intro = $state(app.settings?.projectorIntro !== false && !app.settings?.reduceMotion);
  let firstFrame = $state(false);

  let hls: Hls | null = null;
  let subs: JASSUB | null = null;
  let pgs: PgsRenderer | null = null;
  let hideTimer = 0;
  let reportTimer = 0;
  let upNextTimer = 0;
  let restarting = false;
  const caps = deviceCaps();

  const offset = $derived(res?.offset ?? 0);
  const duration = $derived(res?.duration || item?.duration || 0);
  const now = $derived(scrubbing ?? offset + local);
  const marker = $derived<Marker | null>(res?.markers.find((m) => now >= m.start && now < m.end - 1) ?? null);
  const title = $derived(item ? (item.kind === 'episode' ? item.parentTitle ?? item.title : item.title) : '');
  const subtitle = $derived(item?.kind === 'episode' ? `S${item.season ?? '?'} · E${item.index ?? '?'} · ${item.title}` : item?.year ? String(item.year) : '');

  onMount(() => {
    app.playing = true;
    sound.duck = 1;
    load();
    const onKey = (e: KeyboardEvent) => {
      if (e.key === ' ' || e.key === 'k') { e.preventDefault(); toggle(); }
      if (e.key === 'ArrowLeft' || e.key === 'j') skip(-(app.settings?.seekBack ?? 10));
      if (e.key === 'ArrowRight' || e.key === 'l') skip(app.settings?.seekForward ?? 30);
      if (e.key === 'Escape') close();
      poke();
    };
    window.addEventListener('keydown', onKey);
    const avail = (e: Event) => (airplay = (e as Event & { availability: string }).availability === 'available');
    video.addEventListener('webkitplaybacktargetavailabilitychanged', avail);
    pipOk = !!document.pictureInPictureEnabled || 'webkitSupportsPresentationMode' in video;
    return () => {
      window.removeEventListener('keydown', onKey);
      teardown(true);
      app.playing = false;
      sound.duck = 0;
    };
  });

  async function load() {
    try {
      const page = await api.item(id);
      item = page.item;
      if (item.kind !== 'movie' && item.kind !== 'episode') intro = false;
      nextEp = page.nextEpisode ?? null;
      let start = startAt ?? (item.watched ? 0 : item.position ?? 0);
      if (startAt == null && start > 0 && app.settings?.smartResume !== false) start = Math.max(0, start - 5);
      await startStream(start);
      mediaSession();
    } catch (e) {
      error = (e as Error).message;
      loading = false;
      intro = false;
    }
  }

  async function startStream(start: number, audio?: number | null) {
    loading = true;
    const keepSub = subIndex;
    const r = await api.play(id, start, caps, audio ?? res?.audio);
    disposeSubs();
    hls?.destroy();
    hls = null;
    res = r;
    local = 0;
    const isHls = r.url.includes('.m3u8') || r.mode === 'server';
    if (isHls && !caps.hls && Hls.isSupported()) {
      hls = new Hls({ startPosition: 0, maxBufferLength: 60 });
      hls.loadSource(r.url);
      hls.attachMedia(video);
    } else {
      video.src = r.url;
    }
    if (r.mode === 'direct' || r.mode === 'server') {
      // The whole file is there: seek inside it.
      video.addEventListener('loadedmetadata', () => { if (start > 0) video.currentTime = start; }, { once: true });
      res = { ...r, offset: 0 };
    }
    try {
      await video.play();
    } catch {
      paused = true;
    }
    // Subtitles: keep the one picked before a restart, else the preferred language or a forced track.
    const want = app.settings?.subtitleLanguages?.[0];
    const pick = keepSub ?? (want ? r.subtitles.find((s) => (s.language ?? '').startsWith(want.slice(0, 2)) || (want === 'en' && s.language === 'eng') || (want === 'sv' && s.language === 'swe')) : r.subtitles.find((s) => s.forced))?.index ?? null;
    if (pick != null) setSubtitle(pick);
    clearInterval(reportTimer);
    reportTimer = window.setInterval(() => report(paused ? 'paused' : 'playing'), 10000);
  }

  function disposeSubs() {
    try { subs?.destroy(); } catch {}
    try { pgs?.dispose(); } catch {}
    subs = null;
    pgs = null;
  }

  function setSubtitle(index: number | null) {
    disposeSubs();
    subIndex = index;
    if (index == null || !res) return;
    const track = res.subtitles.find((s) => s.index === index);
    if (!track) return;
    const url = `/api/subs/${res.session}/${index}`;
    const timeOffset = -(res.offset);
    if (track.image) {
      pgs = new PgsRenderer({ video, subUrl: url, workerUrl: pgsWorker, timeOffset, aspectRatio: fill ? 'cover' : 'contain' });
    } else {
      subs = new JASSUB({
        video,
        subUrl: url,
        workerUrl: jassubWorker,
        wasmUrl: jassubWasm,
        modernWasmUrl: jassubModern,
        availableFonts: { 'liberation sans': jassubFont },
        fallbackFont: 'liberation sans',
        timeOffset,
      });
    }
  }

  function teardown(stopped: boolean) {
    clearInterval(reportTimer);
    clearTimeout(upNextTimer);
    if (stopped && item && res) report('stopped');
    disposeSubs();
    hls?.destroy();
    if (res) void api.stop(res.session).catch(() => {});
    if (video) {
      video.pause();
      video.removeAttribute('src');
      video.load();
    }
  }

  function report(state: 'playing' | 'paused' | 'stopped') {
    if (!item || !duration) return;
    void api.progress(item.id, offset + (video?.currentTime ?? 0), duration, state).catch(() => {});
  }

  function mediaSession() {
    if (!('mediaSession' in navigator) || !item) return;
    navigator.mediaSession.metadata = new MediaMetadata({
      title: item.kind === 'episode' ? item.title : item.title,
      artist: item.kind === 'episode' ? `${item.parentTitle} · S${item.season} E${item.index}` : item.year ? String(item.year) : '',
      album: 'Lightcone',
      artwork: item.poster ? [{ src: item.poster, sizes: '600x900', type: 'image/jpeg' }] : [],
    });
    const ms = navigator.mediaSession;
    ms.setActionHandler('play', () => video.play());
    ms.setActionHandler('pause', () => video.pause());
    ms.setActionHandler('seekbackward', () => skip(-(app.settings?.seekBack ?? 10)));
    ms.setActionHandler('seekforward', () => skip(app.settings?.seekForward ?? 30));
    try { ms.setActionHandler('seekto', (d) => d.seekTime != null && seek(d.seekTime)); } catch {}
  }

  // ---------------- control ----------------

  function toggle() {
    if (video.paused) video.play();
    else video.pause();
    sound.play('toggle');
  }

  function skip(by: number) {
    seek(now + by);
    const side = by < 0 ? 'left' : 'right';
    ripple = { side, text: `${by < 0 ? '−' : '+'}${Math.abs(by)}s`, id: Date.now() };
  }

  /** Seeks in film time. Past what a remux has made so far (or before its start), the stream restarts there. */
  async function seek(t: number) {
    if (!res) return;
    t = Math.max(0, Math.min(duration - 2, t));
    if (res.mode === 'direct' || res.mode === 'server') {
      video.currentTime = t;
      return;
    }
    const ready = video.seekable.length ? video.seekable.end(video.seekable.length - 1) : 0;
    const rel = t - res.offset;
    if (rel >= 0 && rel <= ready - 1) {
      video.currentTime = rel;
    } else if (!restarting) {
      restarting = true;
      try {
        await startStream(t);
      } finally {
        restarting = false;
      }
    }
  }

  function poke() {
    controls = true;
    clearTimeout(hideTimer);
    hideTimer = window.setTimeout(() => {
      if (!video?.paused && !sheet && scrubbing == null) controls = false;
    }, 3200);
  }

  function close() {
    sound.play('back');
    if (document.fullscreenElement) void document.exitFullscreen();
    app.back(item ? itemPath(item.id) : '/');
  }

  function pip() {
    const v = video as HTMLVideoElement & { webkitSetPresentationMode?: (m: string) => void; webkitPresentationMode?: string };
    if (document.pictureInPictureElement) void document.exitPictureInPicture();
    else if (v.requestPictureInPicture) void v.requestPictureInPicture().catch(() => v.webkitSetPresentationMode?.('picture-in-picture'));
    else v.webkitSetPresentationMode?.(v.webkitPresentationMode === 'picture-in-picture' ? 'inline' : 'picture-in-picture');
  }

  function showAirplay() {
    (video as HTMLVideoElement & { webkitShowPlaybackTargetPicker?: () => void }).webkitShowPlaybackTargetPicker?.();
  }

  function playNext() {
    if (!nextEp) return;
    clearTimeout(upNextTimer);
    app.navigate(`/play/${encodeURIComponent(nextEp.id)}?start=0`, true);
  }

  // ---------------- gestures ----------------

  let lastTap = 0;
  let tapTimer = 0;
  let pointers = new Map<number, { x: number; y: number }>();
  let dragStart: { x: number; t: number } | null = null;
  let pinchStart = 0;

  function onDown(e: PointerEvent) {
    pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (pointers.size === 1) dragStart = { x: e.clientX, t: now };
    if (pointers.size === 2) {
      const [a, b] = [...pointers.values()];
      pinchStart = Math.hypot(a.x - b.x, a.y - b.y);
      dragStart = null;
    }
  }
  function onMove(e: PointerEvent) {
    if (!pointers.has(e.pointerId)) return;
    pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (pointers.size === 2 && pinchStart) {
      const [a, b] = [...pointers.values()];
      const d = Math.hypot(a.x - b.x, a.y - b.y);
      if (d / pinchStart > 1.25 && !fill) { fill = true; sound.play('toggle'); pinchStart = 0; }
      if (d / pinchStart < 0.8 && fill) { fill = false; sound.play('toggle'); pinchStart = 0; }
      return;
    }
    if (dragStart && Math.abs(e.clientX - dragStart.x) > 14) {
      // Horizontal drag scrubs: the full width covers 3 minutes, more with longer drags.
      const dx = e.clientX - dragStart.x;
      const span = Math.min(duration, 180 + Math.abs(dx) * 0.8);
      scrubbing = Math.max(0, Math.min(duration, dragStart.t + (dx / stage.clientWidth) * span));
      controls = true;
    }
  }
  function onUp(e: PointerEvent) {
    pointers.delete(e.pointerId);
    if (scrubbing != null) {
      const t = scrubbing;
      scrubbing = null;
      dragStart = null;
      void seek(t);
      poke();
      return;
    }
    if (pointers.size > 0 || !dragStart) return;
    dragStart = null;
    const t = performance.now();
    const x = e.clientX / stage.clientWidth;
    if (t - lastTap < 280) {
      clearTimeout(tapTimer);
      lastTap = 0;
      if (x < 0.4) skip(-(app.settings?.seekBack ?? 10));
      else if (x > 0.6) skip(app.settings?.seekForward ?? 30);
      else toggle();
      return;
    }
    lastTap = t;
    tapTimer = window.setTimeout(() => {
      if (controls && !video.paused) controls = false;
      else poke();
    }, 260);
  }

  // Seek bar
  let bar: HTMLDivElement;
  function barDown(e: PointerEvent) {
    e.stopPropagation();
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    barMove(e);
  }
  function barMove(e: PointerEvent) {
    if (!(e.buttons & 1) && e.pointerType === 'mouse' && scrubbing == null && e.type !== 'pointerdown') return;
    const r = bar.getBoundingClientRect();
    scrubbing = Math.max(0, Math.min(1, (e.clientX - r.left) / r.width)) * duration;
    controls = true;
  }
  function barUp(e: PointerEvent) {
    e.stopPropagation();
    if (scrubbing != null) {
      const t = scrubbing;
      scrubbing = null;
      void seek(t);
      poke();
    }
  }

  function onTime() {
    local = video.currentTime;
    if (video.buffered.length) buffered = offset + video.buffered.end(video.buffered.length - 1);
    // Skip intro by itself when asked to.
    if (marker?.kind === 'intro' && app.settings?.autoSkipIntro) seek(marker.end);
    // Up next card over the end credits.
    const secs = app.settings?.upNextSeconds ?? 10;
    const creditsStart = res?.markers.find((m) => m.kind === 'credits' && m.final)?.start ?? duration - 25;
    if (nextEp && secs > 0 && upNext == null && now >= creditsStart && duration > 0) {
      upNext = secs;
      const tick = () => {
        if (upNext == null) return;
        if (upNext <= 1) playNext();
        else {
          upNext -= 1;
          upNextTimer = window.setTimeout(tick, 1000);
        }
      };
      upNextTimer = window.setTimeout(tick, 1000);
    }
  }

  function onEnded() {
    report('stopped');
    if (res && (res.mode === 'remux' || res.mode === 'transcode') && now < duration - 10) return; // still being made
    if (nextEp && (app.settings?.upNextSeconds ?? 10) > 0) playNext();
    else close();
  }

  const progress = $derived(duration ? now / duration : 0);
  const bufferedFrac = $derived(duration ? Math.min(1, buffered / duration) : 0);
</script>

<div
  class="player"
  class:hide-ui={!controls || intro}
  bind:this={stage}
  onpointermove={(e) => { if (e.pointerType === 'mouse') poke(); }}
  role="application"
  aria-label="Player"
>
  <!-- svelte-ignore a11y_media_has_caption -->
  <video
    bind:this={video}
    class:fill
    playsinline
    {...{ 'x-webkit-airplay': 'allow' }}
    preload="auto"
    onplay={() => { paused = false; poke(); report('playing'); }}
    onpause={() => { paused = true; controls = true; report('paused'); }}
    onwaiting={() => (loading = true)}
    onplaying={() => { loading = false; firstFrame = true; }}
    oncanplay={() => (loading = false)}
    ontimeupdate={onTime}
    onended={onEnded}
  ></video>

  <div class="touch" onpointerdown={onDown} onpointermove={onMove} onpointerup={onUp} onpointercancel={onUp} role="presentation"></div>

  {#if ripple}
    {#key ripple.id}
      <div class="ripple {ripple.side}"><span>{ripple.text}</span></div>
    {/key}
  {/if}

  {#if intro}
    <ProjectorIntro {video} {title} ready={firstFrame} ondone={() => { intro = false; controls = false; }} />
  {/if}

  {#if loading && !error && !intro}
    <div class="spinner" aria-label="Loading"><span></span></div>
  {/if}

  {#if error}
    <div class="err panel">
      <p>{error}</p>
      <button class="btn" onclick={close}>Back</button>
    </div>
  {/if}

  <div class="ui">
    <div class="topbar">
      <button class="btn round glass" onclick={close} aria-label="Close"><Icon name="back" /></button>
      <div class="ttl">
        <span class="t label">{title}</span>
        {#if subtitle}<span class="s">{subtitle}</span>{/if}
      </div>
      {#if airplay}<button class="btn round glass" onclick={showAirplay} aria-label="AirPlay"><Icon name="tv" /></button>{/if}
      {#if pipOk}<button class="btn round glass" onclick={pip} aria-label="Picture in Picture"><Icon name="pip" /></button>{/if}
    </div>

    <div class="center">
      <button class="cbtn" onclick={() => skip(-(app.settings?.seekBack ?? 10))} aria-label="Back {app.settings?.seekBack ?? 10} seconds">
        <Icon name="replay" size={30} /><small>{app.settings?.seekBack ?? 10}</small>
      </button>
      <button class="cbtn main" onclick={toggle} aria-label={paused ? 'Play' : 'Pause'}>
        <Icon name={paused ? 'play' : 'pause'} size={40} />
      </button>
      <button class="cbtn" onclick={() => skip(app.settings?.seekForward ?? 30)} aria-label="Forward {app.settings?.seekForward ?? 30} seconds">
        <span class="flip"><Icon name="replay" size={30} /></span><small>{app.settings?.seekForward ?? 30}</small>
      </button>
    </div>

    <div class="bottom">
      {#if marker && !(marker.kind === 'intro' && app.settings?.autoSkipIntro)}
        <button class="btn skipm" onclick={() => seek(marker!.end)}>{marker.label}</button>
      {/if}
      <div class="seek">
        <span class="time">{fmtTime(now)}</span>
        <div class="bar" bind:this={bar} onpointerdown={barDown} onpointermove={barMove} onpointerup={barUp} onpointercancel={barUp} role="slider" aria-valuemin={0} aria-valuemax={duration} aria-valuenow={now} aria-label="Position" tabindex="0">
          <div class="track">
            <div class="buf" style="width: {bufferedFrac * 100}%"></div>
            <div class="fill" style="width: {progress * 100}%"></div>
            {#each res?.markers ?? [] as m}
              <div class="mk" style="left: {(m.start / duration) * 100}%; width: {((m.end - m.start) / duration) * 100}%"></div>
            {/each}
          </div>
          <div class="knob" class:big={scrubbing != null} style="left: {progress * 100}%"></div>
          {#if scrubbing != null}
            <div class="bubble" style="left: {progress * 100}%">{fmtTime(scrubbing)}</div>
          {/if}
        </div>
        <span class="time">−{fmtTime(Math.max(0, duration - now))}</span>
      </div>
      <div class="tools">
        {#if (res?.audioTracks.length ?? 0) > 1}
          <button class="btn ghost" onclick={() => { sheet = 'audio'; sound.play('confirm'); }}><Icon name="audio" size={20} />{#if app.size !== 'compact'}Audio{/if}</button>
        {/if}
        {#if res?.subtitles.length}
          <button class="btn ghost" class:on={subIndex != null} onclick={() => { sheet = 'subs'; sound.play('confirm'); }}><Icon name="subtitles" size={20} />{#if app.size !== 'compact'}Subtitles{/if}</button>
        {/if}
        <button class="btn ghost" onclick={() => { fill = !fill; sound.play('toggle'); }} aria-label={fill ? 'Fit' : 'Fill'}><Icon name="expand" size={20} />{#if app.size !== 'compact'}{fill ? 'Fit' : 'Fill'}{/if}</button>
        {#if res}<span class="mode dim" title={res.reason}>{res.mode === 'direct' ? 'Direct play' : res.mode === 'remux' ? 'Direct stream' : 'Converting'}</span>{/if}
      </div>
    </div>
  </div>

  {#if upNext != null && nextEp}
    <div class="upnext panel">
      <span class="label kicker">Up next in {upNext}</span>
      <span class="ntitle">E{nextEp.index} · {nextEp.title}</span>
      <div class="nbtns">
        <button class="btn primary" onclick={playNext}><Icon name="play" size={16} />Play now</button>
        <button class="btn ghost" onclick={() => { clearTimeout(upNextTimer); upNext = null; nextEp = null; }}>Cancel</button>
      </div>
    </div>
  {/if}
</div>

<Sheet open={sheet === 'audio'} onclose={() => (sheet = '')} title="Audio">
  <div class="opts">
    {#each res?.audioTracks ?? [] as a}
      <button class="opt" class:on={a.index === res?.audio} onclick={() => { sheet = ''; void startStream(now, a.index); }}>
        <span>{a.title ?? (a.language ?? 'Unknown').toUpperCase()} <span class="dim">· {a.codec.toUpperCase()} {a.channels > 2 ? `${a.channels - 1}.1` : a.channels === 2 ? 'stereo' : 'mono'}</span></span>
        {#if a.index === res?.audio}<Icon name="check" size={18} />{/if}
      </button>
    {/each}
  </div>
</Sheet>

<Sheet open={sheet === 'subs'} onclose={() => (sheet = '')} title="Subtitles">
  <div class="opts">
    <button class="opt" class:on={subIndex == null} onclick={() => { sheet = ''; setSubtitle(null); }}><span>Off</span>{#if subIndex == null}<Icon name="check" size={18} />{/if}</button>
    {#each res?.subtitles ?? [] as s}
      <button class="opt" class:on={s.index === subIndex} onclick={() => { sheet = ''; setSubtitle(s.index); }}>
        <span>{s.title ?? (s.language ?? 'Unknown').toUpperCase()} <span class="dim">· {s.forced ? 'Forced · ' : ''}{s.image ? 'Image' : s.codec.toUpperCase()}</span></span>
        {#if s.index === subIndex}<Icon name="check" size={18} />{/if}
      </button>
    {/each}
  </div>
</Sheet>

<style>
  .player {
    position: fixed;
    inset: 0;
    z-index: 80;
    background: #000;
    color: #fff;
    overflow: hidden;
    touch-action: none;
    user-select: none;
    -webkit-user-select: none;
    animation: lights 0.8s var(--ease) both;
  }
  @keyframes lights {
    from { opacity: 0; }
  }
  .player.hide-ui {
    cursor: none;
  }
  video {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: contain;
    transition: object-fit 0.3s;
  }
  video.fill {
    object-fit: cover;
  }
  .player :global(.JASSUB),
  .player :global(canvas) {
    pointer-events: none;
  }
  .touch {
    position: absolute;
    inset: 0;
  }
  .ui {
    position: absolute;
    inset: 0;
    pointer-events: none;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    transition: opacity 0.35s var(--ease);
    background:
      linear-gradient(to bottom, rgba(0, 0, 0, 0.6), transparent 22%),
      linear-gradient(to top, rgba(0, 0, 0, 0.75), transparent 34%);
  }
  .hide-ui .ui {
    opacity: 0;
  }
  .ui > * {
    pointer-events: auto;
  }
  .hide-ui .ui > * {
    pointer-events: none;
  }
  .topbar {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: calc(12px + var(--safe-top)) calc(16px + var(--safe-right)) 0 calc(16px + var(--safe-left));
  }
  .glass {
    background: rgba(255, 255, 255, 0.12);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    color: #fff;
    border: 0;
    box-shadow: none;
  }
  .ttl {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
  }
  .t {
    font-weight: 700;
    font-size: 17px;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .s {
    font-size: 13.5px;
    opacity: 0.75;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .center {
    position: absolute;
    left: 50%;
    top: 50%;
    translate: -50% -50%;
    display: flex;
    align-items: center;
    gap: clamp(28px, 8vw, 72px);
  }
  .cbtn {
    position: relative;
    width: 64px;
    height: 64px;
    border-radius: 50%;
    display: grid;
    place-items: center;
    color: #fff;
    background: rgba(0, 0, 0, 0.4);
    backdrop-filter: blur(14px);
    -webkit-backdrop-filter: blur(14px);
    transition: transform 0.2s var(--ease), background-color 0.2s;
  }
  .cbtn:active {
    transform: scale(0.88);
  }
  .cbtn.main {
    width: 84px;
    height: 84px;
    background: rgba(255, 255, 255, 0.16);
  }
  .cbtn small {
    position: absolute;
    font-size: 10.5px;
    font-weight: 700;
    top: 50%;
    left: 50%;
    translate: -50% -38%;
  }
  .flip {
    display: grid;
    transform: scaleX(-1);
  }
  .bottom {
    padding: 0 calc(18px + var(--safe-right)) calc(14px + var(--safe-bottom)) calc(18px + var(--safe-left));
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .skipm {
    align-self: flex-end;
    background: rgba(255, 255, 255, 0.92);
    color: #000;
    border: 0;
    margin-bottom: 8px;
    animation: rise 0.4s var(--ease);
  }
  .seek {
    display: flex;
    align-items: center;
    gap: 12px;
  }
  .time {
    font-size: 13px;
    font-variant-numeric: tabular-nums;
    min-width: 52px;
    opacity: 0.9;
  }
  .time:last-child {
    text-align: right;
  }
  .bar {
    position: relative;
    flex: 1;
    height: 36px;
    display: flex;
    align-items: center;
    cursor: pointer;
    touch-action: none;
  }
  .track {
    position: relative;
    width: 100%;
    height: 5px;
    border-radius: 3px;
    background: rgba(255, 255, 255, 0.22);
    overflow: hidden;
    transition: height 0.2s var(--ease);
  }
  .bar:active .track {
    height: 8px;
  }
  .buf {
    position: absolute;
    inset: 0 auto 0 0;
    background: rgba(255, 255, 255, 0.28);
  }
  .fill {
    position: absolute;
    inset: 0 auto 0 0;
    background: var(--accent);
    box-shadow: 0 0 12px rgba(var(--accent-rgb), 0.7);
  }
  .mk {
    position: absolute;
    top: 0;
    bottom: 0;
    background: rgba(255, 255, 255, 0.25);
  }
  .knob {
    position: absolute;
    top: 50%;
    width: 15px;
    height: 15px;
    border-radius: 50%;
    background: #fff;
    translate: -50% -50%;
    box-shadow: 0 2px 8px rgba(0, 0, 0, 0.5);
    transition: width 0.2s var(--ease), height 0.2s var(--ease);
  }
  .knob.big {
    width: 22px;
    height: 22px;
  }
  .bubble {
    position: absolute;
    bottom: 34px;
    translate: -50% 0;
    padding: 6px 10px;
    border-radius: 8px;
    background: rgba(20, 20, 20, 0.85);
    backdrop-filter: blur(10px);
    font-size: 14px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
  }
  .tools {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .tools .btn {
    color: #fff;
  }
  .tools .btn.on {
    color: var(--accent-text);
  }
  .mode {
    margin-left: auto;
    font-size: 12px;
    color: rgba(255, 255, 255, 0.55);
  }
  .ripple {
    position: absolute;
    top: 0;
    bottom: 0;
    width: 40%;
    display: grid;
    place-items: center;
    pointer-events: none;
    animation: ripple 0.7s var(--ease) both;
  }
  .ripple.left {
    left: 0;
    background: radial-gradient(circle at 0% 50%, rgba(255, 255, 255, 0.18), transparent 70%);
  }
  .ripple.right {
    right: 0;
    background: radial-gradient(circle at 100% 50%, rgba(255, 255, 255, 0.18), transparent 70%);
  }
  .ripple span {
    font-size: 20px;
    font-weight: 800;
    text-shadow: 0 2px 10px rgba(0, 0, 0, 0.6);
  }
  @keyframes ripple {
    0% { opacity: 0; }
    20% { opacity: 1; }
    100% { opacity: 0; }
  }
  .spinner {
    position: absolute;
    left: 50%;
    top: 50%;
    translate: -50% -50%;
    pointer-events: none;
  }
  .spinner span {
    display: block;
    width: 46px;
    height: 46px;
    border-radius: 50%;
    border: 3px solid rgba(255, 255, 255, 0.18);
    border-top-color: var(--accent);
    animation: spin 0.9s linear infinite;
  }
  @keyframes spin {
    to { transform: rotate(360deg); }
  }
  .err {
    position: absolute;
    left: 50%;
    top: 50%;
    translate: -50% -50%;
    padding: 20px;
    text-align: center;
    color: var(--text);
  }
  .upnext {
    position: absolute;
    right: calc(18px + var(--safe-right));
    bottom: calc(130px + var(--safe-bottom));
    padding: 16px;
    width: min(320px, calc(100vw - 36px));
    display: flex;
    flex-direction: column;
    gap: 6px;
    color: var(--text);
    background: color-mix(in srgb, var(--panel) 85%, transparent);
    backdrop-filter: blur(20px);
    -webkit-backdrop-filter: blur(20px);
    animation: rise 0.5s var(--ease);
  }
  .kicker {
    font-size: 12px;
    font-weight: 700;
    letter-spacing: 0.12em;
    text-transform: uppercase;
    color: var(--accent-text);
  }
  .ntitle {
    font-weight: 600;
  }
  .nbtns {
    display: flex;
    gap: 8px;
    margin-top: 6px;
  }
  .opts {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .opt {
    display: flex;
    justify-content: space-between;
    align-items: center;
    min-height: 50px;
    padding: 0 14px;
    border-radius: var(--radius);
    font-size: 15.5px;
    text-align: left;
  }
  .opt:active {
    background: var(--panel-hi);
  }
  .opt.on {
    color: var(--accent-text);
    font-weight: 600;
  }
</style>
