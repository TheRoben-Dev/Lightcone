<script lang="ts">
  // The player. Safari plays the server's stream natively (hls.js elsewhere); Lightcone draws its own
  // controls and gestures on top. Styled subtitles render with libass (JASSUB) or the PGS renderer,
  // so nothing is burned in. Picture in Picture and AirPlay come from Safari itself.
  import { locale } from '../lib/i18n.svelte';
  import { sideways } from '../lib/sideways';
  import { onMount, tick, untrack } from 'svelte';
  import Hls from 'hls.js';
  import JASSUB from 'jassub';
  import jassubWorker from 'jassub/dist/jassub-worker.js?url';
  import jassubWasm from 'jassub/dist/jassub-worker.wasm?url';
  import jassubModern from 'jassub/dist/jassub-worker-modern.wasm?url';
  import jassubFont from 'jassub/dist/default.woff2?url';
  import { PgsRenderer } from 'libpgs';
  import pgsWorker from 'libpgs/dist/libpgs.worker.js?url';
  import { api, ApiError, deviceCaps, fmtTime, type Item, type ItemPage, type PlayResponse, type Marker, type PreviewFrame, type SubResult, type SubtitleTrack } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';
  import { appear, fold, shrinkOut } from '../lib/motion';
  import ProjectorIntro from '../components/ProjectorIntro.svelte';
  import { tv, focus } from '../lib/tv';
  import { NativeVideo } from '../lib/tv/native-video';
  import Toggle from '../components/Toggle.svelte';
  import ReportSheet from '../components/ReportSheet.svelte';
  import CastSheet from '../components/CastSheet.svelte';
  import Choice from '../components/Choice.svelte';
  import Stepper from '../components/Stepper.svelte';
  import { session, canSetVolume, fullscreen } from '../lib/session.svelte';
  import { shufflePlayed } from '../lib/actions';
  import { socialApi } from '../lib/social.svelte';
  import SceneMaker from '../components/SceneMaker.svelte';
  import { room } from '../lib/party.svelte';
  import { watching } from '../lib/watching.svelte';
  import Company from '../components/Company.svelte';
  import PartyPanel from '../components/PartyPanel.svelte';
  import PartyBubbles from '../components/PartyBubbles.svelte';
  import HouseShow from '../components/HouseShow.svelte';
  import HouseRow from '../components/HouseRow.svelte';
  import { KINDS, type Throw } from '../lib/house';
  import { marks } from '../lib/marks.svelte';
  import MarkBar from '../components/MarkBar.svelte';
  import MarkBubbles from '../components/MarkBubbles.svelte';
  import MarkList from '../components/MarkList.svelte';
  let canCast = $state(false);
  let casting = $state(false);
  let castOn = false;
  // AirPlay: the TV fetches the stream itself and draws the picture, so what this page draws on top
  // (styled subtitles) stays behind. Text subtitles then go inside the stream instead.
  let wireless = $state(false);
  let awayHinted = false;

  let { id, startAt, shuffle = null, list = null, party = null }: { id: string; startAt: number | null; shuffle?: string | null; list?: string | null; party?: string | null } = $props();

  let video: HTMLVideoElement;
  // TV shells with a native player (Android TV: Media3) draw the picture under this page instead.
  const native = tv.on && !!tv.shell?.player;
  let nv: NativeVideo | null = null;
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
  let sheet = $state<'' | 'audio' | 'subs' | 'subsearch' | 'chapters' | 'options' | 'help' | 'marks' | 'report'>('');
  /** Where it was when "Something's wrong" was pressed. */
  let wrongAt = $state<number | null>(null);
  // Subtitle search (through the media server).
  const subLangs = [['en', 'English'], ['sv', 'Swedish'], ['no', 'Norwegian'], ['da', 'Danish'], ['fi', 'Finnish'], ['de', 'German'], ['fr', 'French'], ['es', 'Spanish'], ['it', 'Italian'], ['nl', 'Dutch'], ['pl', 'Polish'], ['pt', 'Portuguese'], ['ja', 'Japanese'], ['ko', 'Korean'], ['zh', 'Chinese']];
  let subSetup = $state(false);
  let subLang = $state(app.settings?.subtitleLanguages?.[0] || 'en');
  const subHeights = [{ value: 100, label: 'Bottom' }, { value: 95, label: 'A little higher' }, { value: 90, label: 'Higher' }, { value: 80, label: 'Much higher' }];
  const qualities = [
    { value: 'original', label: 'Original' }, { value: '20000', label: '20 Mbps · 1080p' }, { value: '12000', label: '12 Mbps · 1080p' }, { value: '8000', label: '8 Mbps · 1080p' },
    { value: '4000', label: '4 Mbps · 720p' }, { value: '2000', label: '2 Mbps · 720p' }, { value: '1000', label: '1 Mbps · 480p' },
  ];
  let subFound = $state<SubResult[] | null>(null);
  let subErr = $state('');
  let subBusy = $state('');
  /** The track automatic sync is working on. */
  let syncing = $state<number | null>(null);
  let subIndex = $state<number | null>(null);
  let upNext = $state<number | null>(null);
  let airplay = $state(false);
  let pipOk = $state(false);
  let fs = $state(fullscreen.on);
  let fsLeft = 0;
  const fsOk = !tv.on && fullscreen.ok;
  const volumeOk = !tv.on && canSetVolume;
  let rate = $state(1);
  let subDelay = $state(0);
  let audioDelay = $state(0);
  let quality = $state<string | null>(null);
  /** A choice of subtitles was made here (off counts), so a restart keeps it. */
  let subPicked = false;
  /** A short note over the picture: the volume, the speed. */
  let osd = $state<{ text: string; id: number } | null>(null);
  let osdTimer = 0;
  // Seek bar: where the mouse is, and the picture there.
  let hover = $state<number | null>(null);
  let frame = $state<PreviewFrame | null>(null);
  // "Previously": waiting for a pick before the episode starts.
  let recap = $state<ItemPage['recap']>(null);
  let recapDone: ((play: boolean) => void) | null = null;
  // "Still watching?" after a few episodes in a row.
  let still = $state(false);
  // The projector intro runs while the stream starts (Settings > Playback; off with reduce motion).
  /** In a watch party: what's pressed goes to everyone. */
  const together = $derived(!!party && room.id === party && !!room.p);
  // svelte-ignore state_referenced_locally
  let intro = $state(!party && app.settings?.projectorIntro !== false && !app.settings?.reduceMotion);
  let firstFrame = $state(false);
  // The pre-show (desktop PreShow): trailers before a movie from the top, then the film.
  let trailer = $state<Item | null>(null);
  let trailers = $state<Item[]>([]);
  let preTotal = $state(0);
  let featureStart = 0;
  const playId = $derived(trailer?.id ?? id);
  let vw = $state(0);
  let vh = $state(0);
  let sw = $state(0);
  let sh = $state(0);
  const grain = $derived(app.settings?.filmGrain ?? 'off');
  const matte = $derived(app.settings?.scopeMatte ?? 'black');
  // The bars above and below a wide film (as a fraction of the stage height), when fitted.
  const matteBar = $derived(!fill && vw && vh && sw && sh && vw / vh > sw / sh + 0.05 ? (1 - (sw / (vw / vh)) / sh) / 2 : 0);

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
  /** Openings are skipped: as picked for this show, else as in Settings. */
  const stopped = $derived(together ? !room.p!.playing : paused);
  const skipIntro = $derived(res?.choice?.skipIntro ?? !!app.settings?.autoSkipIntro);
  let left = false;
  /** The intro that was skipped by itself. Whoever goes back to it wants to see it. */
  let skipped = $state('');
  const marker = $derived<Marker | null>(res?.markers.find((m) => now >= m.start && now < m.end - 1) ?? null);
  const skips = $derived(marker?.kind === 'intro' && skipIntro && !party && skipped !== `${id} ${marker.start}`);
  // Reactions that stay in the film. Not in a party, where people throw things at each other right now.
  const markable = $derived(!party && !trailer && !!item && (item.kind === 'movie' || item.kind === 'episode') && !id.startsWith('extra:'));
  let reacting = $state(false);
  /** The moment a comment is being written about. */
  let writing = $state<number | null>(null);
  const here = () => offset + (video?.currentTime ?? 0);
  async function leave(kind: Throw) {
    marks.ready = true;
    await tick();
    void marks.leave(kind, here());
  }
  function comment() {
    reacting = true;
    writing = here();
    poke();
  }
  /** On the seek bar: only what the film has passed. Close together they are one dot. */
  const dots = $derived(marks.on && markable && duration ? [...new Set(marks.passed.map((m) => Math.round((m.at / duration) * 250) / 2.5))].filter((x) => x <= 100) : []);
  const title = $derived(trailer ? trailer.title : item ? (item.kind === 'episode' ? item.parentTitle ?? item.title : item.title) : '');
  const curSub = $derived(res?.subtitles.find((s) => s.index === subIndex) ?? null);
  const subtitle = $derived(trailer ? trailer.subtitle ?? 'Coming soon' : item?.kind === 'episode' ? `S${item.season ?? '?'} · E${item.index ?? '?'} · ${item.title}` : item?.year ? String(item.year) : '');

  // ---------------- watch party ----------------
  // Everyone's player follows the party's clock (lib/party): clearly off, it plays a few percent faster or
  // slower for a while; far off, it jumps. What is pressed here goes to the party first, and comes back to all.

  /** We paused it, so its pause event isn't someone pressing pause. */
  let holding = false;
  /** The browser wants a tap before it plays with sound. */
  let blocked = $state(false);
  /** Loading for a reason of our own (another sound track, say): the others don't wait. */
  let apart = false;
  /** Finding out whether it may play. */
  let asking = false;
  let unready = 0;
  /** A stream was asked for and isn't there yet. */
  let starting = false;
  let wentAt = -1e9;
  /** How long a stream takes to start over, to land where the party will be by then. */
  let lead = 2;
  let count = $state(0);
  const under = $derived(app.width < 700 && app.height > app.width);

  const off = () => offset + video.currentTime - room.place();
  /** The picture can go on from where the party is. */
  function fits(): boolean {
    return !!res && !starting && !restarting && !blocked && !video.seeking && video.readyState >= 3 && (room.p?.ended || video.ended || Math.abs(off()) < (room.run ? 3.5 : 1.6));
  }
  function status() {
    if (fits()) unready = 0;
    else unready ||= performance.now();
    if (!unready) apart = false;
    // A hiccup too short to see stops nobody.
    const ready = !unready || (!!room.p?.running && performance.now() - unready < 1000);
    return { ready, position: offset + (video?.currentTime ?? 0), ended: !!video?.ended, apart };
  }
  function pauseHere() {
    holding = true;
    video.pause();
  }
  function playHere() {
    holding = false;
    video.play().then(() => (blocked = false), (e) => { if ((e as Error).name === 'NotAllowedError') blocked = true; });
  }
  function tune(r: number) {
    if (native || video.playbackRate === r) return;
    video.playbackRate = r;
    if (r !== 1) room.stats.tuned++;
  }
  /** How far off the last looks were: one look alone says little. */
  let looks: number[] = [];
  let tunedAt = -1e9;
  /** What a jump costs here: the party has gone that much further when the picture is back. */
  let cost = 0.25;
  let pause = 3000;
  let landed = true;
  const middle = (n: number) => looks.slice(-n).sort((a, b) => a - b)[n >> 1];
  function goTo(t: number, wait = 1500) {
    if (performance.now() - wentAt < wait) return false;
    wentAt = performance.now();
    looks = [];
    void go(t);
    return true;
  }
  function jump() {
    const since = performance.now() - wentAt;
    if (!goTo(room.place() + (remade(room.place()) ? lead : cost), pause)) return;
    // Jumping over and over is worse than being behind: each one soon after another waits longer.
    pause = since < 60_000 ? Math.min(30_000, pause * 2) : 3000;
    landed = false;
    room.stats.jumps++;
  }
  /**
   * Nobody notices a quarter of a second between two homes, but everybody hears a player that keeps adjusting
   * itself: in Safari each change of speed breaks up the sound. So it plays at its own pace until it is clearly
   * off, then makes up for that in one go at one steady speed.
   */
  function follow() {
    const p = room.p;
    if (!together || !p || !res || restarting || !video || p.item?.id !== id) return;
    // (WebKit can say it waits and never that it goes on.)
    if (loading && !starting && video.readyState >= 3 && !video.seeking) loading = false;
    count = p.running && !room.run && p.at - room.clock() > 400 ? Math.ceil((p.at - room.clock()) / 1000) : 0;
    if (p.ended || (video.ended && p.running)) return;
    if (!room.run) {
      tune(1);
      looks = [];
      if (asking) return;
      if (!video.paused) pauseHere();
      if (Math.abs(off()) > 0.5 && !video.seeking && scrubbing == null) goTo(room.place());
      return;
    }
    if (blocked || video.seeking) return;
    const by = off();
    if (by > 0.8 && by < 6) {
      // Ahead by a moment: stand still until the others are here.
      looks = [];
      if (!video.paused) pauseHere();
      return;
    }
    if (video.paused) {
      looks = [];
      if (!(holding && by > 0.15)) playHere();
    }
    if (by >= 6 || by < -6) return jump();
    if (video.readyState < 3) return void (looks = []);
    looks.push(by);
    if (looks.length > 10) looks.shift();
    if (video.playbackRate !== 1) {
      const now = middle(3);
      if (looks.length >= 3 && (video.playbackRate > 1 ? now > -0.04 : now < 0.04)) {
        tune(1);
        looks = [];
        tunedAt = performance.now();
      }
      return;
    }
    if (looks.length < 10) return;
    const far = middle(10);
    if (!landed) {
      landed = true;
      cost = Math.max(0.1, Math.min(4, cost - far));
    }
    if (far < -3) jump();
    else if (Math.abs(far) > 0.9 || (Math.abs(far) > 0.3 && performance.now() - tunedAt > 20_000)) {
      looks = [];
      tune(far < -0.9 ? 1.1 : far < 0 ? 1.05 : 0.95);
    }
  }
  /** That place isn't in the stream yet: it would have to start over there. */
  function remade(t: number): boolean {
    if (!res || res.mode === 'direct' || res.mode === 'server') return false;
    const ready = video.seekable.length ? video.seekable.end(video.seekable.length - 1) : 0;
    return t < res.offset || t - res.offset > ready - 1;
  }
  const acts: Record<string, (t: string) => string> = { play: () => 'pressed play', pause: () => 'paused', seek: (t) => `went to ${t}`, next: () => 'started the next episode' };
  const waits = $derived(together && room.p!.playing && !room.p!.running ? room.p!.waiting.filter((w) => w !== room.p!.me).map((w) => room.nameOf(w)).filter(Boolean) : []);
  const lobby = $derived(together && !room.p!.started && !room.p!.playing);
  function leaveParty() {
    room.leave();
    close();
  }

  $effect(() => sound.setFilmPlaying(!paused));

  // ---------------- sharing a scene ----------------

  /** While a scene is picked: where the film was, and whether it was playing. */
  let making = $state.raw<{ at: number; on: boolean } | null>(null);
  const scenes = $derived(!tv.on && !native && !party && !wireless && !trailer && !!res && (item?.kind === 'movie' || item?.kind === 'episode') && !id.startsWith('extra:'));
  function makeScene() {
    if (!scenes || making || loading || duration < 2) return;
    sheet = '';
    reacting = false;
    writing = null;
    clearTimeout(upNextTimer);
    upNext = null;
    making = { at: now, on: !paused };
    video.pause();
    applyRate();
  }
  /** Stands still at a place in the film, also when the stream has to start over for it. */
  async function stand(t: number) {
    const again = remade(t);
    // (A new stream starts playing by itself.)
    if (again) video.muted = true;
    await go(t);
    if (again) {
      video.pause();
      video.muted = volumeOk && session.muted;
    } else if (video.seeking) await new Promise<void>((done) => {
      video.addEventListener('seeked', () => done(), { once: true });
      setTimeout(done, 700);
    });
  }
  /** Back to where the film was. */
  async function sceneDone() {
    const was = making;
    if (!was) return;
    await stand(was.at);
    making = null;
    upNext = null;
    applyRate();
    if (was.on) void video.play().catch(() => {});
  }
  async function shareScene(b: { start: number; end: number; text: string; spoiler: boolean; share: boolean; to: string[] }) {
    if (!res || !item) return false;
    try {
      await socialApi.share({ ...b, itemId: item.id, session: res.session, audio: res.audio, subtitle: subIndex, subDelay, audioDelay });
      app.notify('Making your scene. You’ll hear when it’s ready.', 'good');
      void sceneDone();
      return true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return false;
    }
  }

  onMount(() => {
    app.playing = true;
    if (native) {
      nv = new NativeVideo();
      video = nv as unknown as HTMLVideoElement;
      const on = (type: string, fn: () => void) => nv!.addEventListener(type, fn);
      on('play', onPlay);
      on('pause', onPause);
      on('waiting', () => (loading = true));
      on('playing', onPlaying);
      on('loadedmetadata', onSize);
      on('resize', onSize);
      on('canplay', () => (loading = false));
      on('timeupdate', onTime);
      on('ended', onEnded);
      nv.addEventListener('error', (e) => { error = String((e as CustomEvent).detail ?? 'The TV couldn’t play this.'); loading = false; intro = false; });
      document.documentElement.classList.add('lc-native-video');
    }
    if (tv.on) {
      focus.player = {
        shown: () => (controls && !intro) || !!recap || still,
        show: () => poke(),
        hide: () => { if (!paused) controls = false; },
        toggle,
        skip: (d) => skip(d < 0 ? -(app.settings?.seekBack ?? 10) : app.settings?.seekForward ?? 30),
        jump: (d) => skip(d * 60),
        stop: close,
        close,
      };
    }
    load();
    const onKey = (e: KeyboardEvent) => {
      session.run = 0;
      // It has keys of its own.
      if (making) return;
      if (e.key === 'Escape') {
        if (sheet) sheet = '';
        else if (casting) casting = false;
        // The browser spends the first Escape on leaving full screen (some still send the key).
        else if (!fullscreen.on && performance.now() - fsLeft > 400) close();
        return;
      }
      const typing = (e.target as HTMLElement | null)?.closest?.('input, textarea');
      if (e.key === 'Shift') return;
      if (typing || sheet || casting || recap || e.ctrlKey || e.metaKey || e.altKey) return;
      // Shift and a number throws something, and the controls stay away.
      const nr = (together || markable) && e.shiftKey ? /^Digit([1-5])$/.exec(e.code) : null;
      if (nr) {
        e.preventDefault();
        const kind = KINDS[Number(nr[1]) - 1];
        if (!e.repeat) { if (together) room.throw(kind); else void leave(kind); }
        return;
      }
      const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;
      // Space on a focused button presses that button.
      const onButton = document.activeElement instanceof HTMLButtonElement && document.activeElement.matches(':focus-visible');
      const actions: Record<string, () => void> = {
        k: toggle,
        ArrowLeft: () => skip(-(app.settings?.seekBack ?? 10)),
        j: () => skip(-(app.settings?.seekBack ?? 10)),
        ArrowRight: () => skip(app.settings?.seekForward ?? 30),
        l: () => skip(app.settings?.seekForward ?? 30),
        ArrowUp: () => changeVolume(0.05),
        ArrowDown: () => changeVolume(-0.05),
        m: toggleMute,
        f: toggleFs,
        c: toggleSubs,
        ...(markable ? { t: comment } : {}),
        n: () => { if (nextEp) playNext(); },
        s: makeScene,
        '<': () => stepRate(-1),
        '>': () => stepRate(1),
        ...(marker && !trailer ? { i: () => void seek(marker!.end) } : {}),
        PageUp: () => chapter(-1),
        PageDown: () => chapter(1),
        '?': () => (sheet = 'help'),
      };
      if (!tv.on) for (let i = 0; i <= 9; i++) actions[String(i)] = () => void seek((duration * i) / 10);
      if (e.key === ' ' && !onButton) actions[' '] = toggle;
      if (actions[key]) {
        e.preventDefault();
        actions[key]();
      }
      poke();
    };
    window.addEventListener('keydown', onKey);
    const onFs = () => {
      fs = fullscreen.on;
      if (!fs) fsLeft = performance.now();
    };
    document.addEventListener('fullscreenchange', onFs);
    document.addEventListener('webkitfullscreenchange', onFs);
    const sleeper = window.setInterval(sleepTick, 1000);
    const where = () => offset + (video?.currentTime ?? 0);
    watching.place = where;
    const shut = () => void navigator.sendBeacon?.('/api/watching/closed');
    window.addEventListener('pagehide', shut);
    if (!watching.mine) void watching.load();
    const follower = party ? window.setInterval(follow, 200) : 0;
    if (party) {
      room.status = status;
      room.moved = follow;
      room.acted = (who, what, position) => { said = { who, what: acts[what]?.(fmtTime(position)) ?? '', id: Date.now() }; clearTimeout(saidTimer); saidTimer = window.setTimeout(() => (said = null), 2600); };
    }
    const onWireless = () => {
      const on = !!(video as HTMLVideoElement & { webkitCurrentPlaybackTargetIsWireless?: boolean }).webkitCurrentPlaybackTargetIsWireless;
      if (on === wireless) return;
      wireless = on;
      if (on && !awayHinted && (location.protocol === 'https:' || location.hostname.endsWith('.ts.net'))) {
        awayHinted = true;
        app.notify('Nothing on the TV? Open Lightcone with the server’s home address, so the TV can reach it.');
      }
      if (subIndex != null) setSubtitle(subIndex);
      else showTextTrack(false);
    };
    const avail = (e: Event) => (airplay = (e as Event & { availability: string }).availability === 'available');
    if (!native) {
      video.addEventListener('webkitplaybacktargetavailabilitychanged', avail);
      video.addEventListener('webkitcurrentplaybacktargetiswirelesschanged', onWireless);
      pipOk = !!document.pictureInPictureEnabled || 'webkitSupportsPresentationMode' in video;
    }
    return () => {
      window.removeEventListener('keydown', onKey);
      document.removeEventListener('fullscreenchange', onFs);
      document.removeEventListener('webkitfullscreenchange', onFs);
      clearInterval(sleeper);
      clearInterval(follower);
      if (watching.place === where) watching.place = null;
      window.removeEventListener('pagehide', shut);
      clearTimeout(saidTimer);
      if (party && room.status === status) room.status = room.moved = room.acted = null;
      if (party && app.route.name !== 'play') room.leave();
      clearTimeout(laterTimer);
      clearTimeout(osdTimer);
      recapDone?.(false);
      teardown(true);
      marks.close();
      // Left by the Back button or the menu: the page isn't a player any more, so the sitting is over.
      if (app.route.name !== 'play') session.end();
      if (tv.on) focus.player = null;
      nv?.dispose();
      document.documentElement.classList.remove('lc-native-video');
      app.playing = false;
      sound.setFilmPlaying(false);
    };
  });

  /** What someone else did to the film. */
  let said = $state<{ who: string; what: string; id: number } | null>(null);
  let saidTimer = 0;

  async function load() {
    try {
      if (party) {
        await room.enter(party);
        const have = room.p?.item?.id;
        if (left || !have) return;
        // It was your own film a moment ago: it goes on without anyone pressing play.
        if (watching.start === party) {
          watching.start = '';
          if (!room.p?.started) void room.act('play');
        }
        if (have !== id) return app.navigate(`/play/${encodeURIComponent(have)}?party=${encodeURIComponent(party)}`, true);
      }
      const page = await api.item(id);
      const extra = id.startsWith('extra:');
      let start = party ? room.place() : startAt ?? (page.item.watched ? 0 : page.item.position ?? 0);
      const continued = session.continued;
      session.continued = false;
      const fromTop = !party && page.item.kind === 'movie' && !extra && start <= 30 && !continued;
      // Ask for the pre-show before anything goes on screen, so the projector waits for the film.
      const pre = fromTop && (app.settings?.preShowTrailers ?? 0) > 0 ? await api.preshow(id).catch(() => [] as Item[]) : [];
      item = page.item;
      if ((item.kind !== 'movie' && item.kind !== 'episode') || extra) intro = false;
      if (shuffle) {
        shufflePlayed.add(id);
        nextEp = await api.next({ shuffle, after: id, played: [...shufflePlayed] }).catch(() => null);
      } else if (list) nextEp = await api.next({ list, after: id }).catch(() => null);
      else nextEp = page.nextEpisode ?? null;
      if (page.recap && !party && start <= 30 && !continued && !shuffle) {
        loading = false;
        recap = page.recap;
        if (tv.on) setTimeout(() => focus.pageChanged(), 60);
        const go = await new Promise<boolean>((done) => (recapDone = done));
        recapDone = null;
        recap = null;
        if (!go) return;
      }
      canCast = !party && !!page.canCast && !extra && !native;
      if (!party && startAt == null && start > 0 && app.settings?.smartResume !== false) start = Math.max(0, start - 5);
      if (pre.length) {
        featureStart = start;
        preTotal = pre.length;
        trailers = pre.slice(1);
        trailer = pre[0];
        start = 0;
      }
      if (markable) marks.open(id, pre.length ? featureStart : start, !!item.watched);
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
    starting = true;
    const first = !res || !!trailer;
    const keepSub = subIndex;
    firstFrame = false;
    if (together && res && !restarting) apart = true;
    const began = performance.now();
    const r = await api.play(playId, start, caps, { audio: audio ?? (first ? null : res?.audio), quality, audioDelay: first ? null : audioDelay, hls: wireless && subPicked && keepSub != null });
    disposeSubs();
    hls?.destroy();
    hls = null;
    res = r;
    if (first && !trailer) {
      rate = party ? 1 : r.choice?.speed ?? 1;
      subDelay = r.choice?.subDelay ?? 0;
      audioDelay = r.choice?.audioDelay ?? 0;
    }
    local = 0;
    starting = false;
    // A remux begins at the keyframe before the asked moment: go on to the moment itself.
    const ahead = r.mode === 'direct' || r.mode === 'server' ? start : Math.max(0, start - r.offset);
    if (r.mode !== 'direct' && r.mode !== 'server') local = ahead;
    const isHls = r.url.includes('.m3u8') || r.mode === 'server';
    if (nv) {
      // Native: direct-played files switch tracks inside the player; the picked ones go along.
      const audioOrder = r.mode === 'direct' && r.audio != null ? r.audioTracks.findIndex((a) => a.index === r.audio) : null;
      nv.next = { title, audioOrder: audioOrder != null && audioOrder >= 0 ? audioOrder : null, textOrder: -1 };
      video.src = r.url;
    } else if (isHls && !caps.hls && Hls.isSupported()) {
      hls = new Hls({ startPosition: r.mode === 'server' ? 0 : ahead, maxBufferLength: 60 });
      hls.loadSource(r.url);
      hls.attachMedia(video);
    } else {
      // Apple plays it natively, and AirPlay hands this address to the TV: use the one that needs no sign-in.
      video.src = caps.hls ? new URL(r.tvUrl, location.href).href : r.url;
    }
    if (!hls || r.mode === 'server') video.addEventListener('loadedmetadata', () => { if (ahead > 0) video.currentTime = ahead; }, { once: true });
    // The whole file is there, on the film's own clock.
    if (r.mode === 'direct' || r.mode === 'server') res = { ...r, offset: 0 };
    applyRate();
    if (together) {
      video.addEventListener('canplay', () => { if (!first) lead = Math.min(8, Math.max(0.5, (performance.now() - began) / 1000)); follow(); }, { once: true });
      // Asks for the sound now, so the browser lets it start by itself later.
      if (!room.run) {
        // (It has to get its answer: paused before that, Safari never says that it needs a tap.)
        asking = true;
        holding = true;
        video.play().then(() => (blocked = false), (e) => { if ((e as Error).name === 'NotAllowedError') blocked = true; }).finally(() => {
          asking = false;
          if (!room.run) pauseHere();
        });
      } else playHere();
    } else {
      try {
        await video.play();
      } catch {
        paused = true;
      }
    }
    // Subtitles: keep what was picked before a restart, else what's remembered or preferred.
    const pick = subPicked ? (r.subtitles.some((s) => s.index === keepSub) ? keepSub : null) : r.signsOnly ? signs() : r.choice?.subtitlesOff ? null : wantedSub();
    if (pick != null) setSubtitle(pick);
    clearInterval(reportTimer);
    reportTimer = window.setInterval(() => report(paused ? 'paused' : 'playing'), 10000);
  }

  const langIs = (track: string | null | undefined, want: string) => {
    const t = (track ?? '').toLowerCase();
    // Files say "eng" or "en"; settings say "en".
    const three: Record<string, string[]> = { en: ['eng'], sv: ['swe'], de: ['ger', 'deu'], fr: ['fre', 'fra'], es: ['spa'], ja: ['jpn'], da: ['dan'], no: ['nor', 'nob'], fi: ['fin'], nl: ['dut', 'nld'], it: ['ita'], pl: ['pol'], pt: ['por'], ko: ['kor'], zh: ['chi', 'zho'] };
    return t === want || t.startsWith(want + '-') || !!three[want]?.includes(t);
  };
  /** The subtitle to show without being asked: the remembered language, the preferred one, or a forced track. */
  function wantedSub(): number | null {
    if (!res) return null;
    if (res.subtitlePick != null) return res.subtitlePick;
    const lang = res.choice?.subtitle ?? app.settings?.subtitleLanguages?.[0];
    const track = lang ? (res.subtitles.find((s) => langIs(s.language, lang) && !s.forced) ?? res.subtitles.find((s) => langIs(s.language, lang))) : res.subtitles.find((s) => s.forced);
    return track?.index ?? null;
  }
  /** A dub's track for signs and songs, if the file has one. */
  const signs = () => (res?.subtitles.find((s) => s.forced || /\bsigns?\b|\bsongs?\b/i.test(s.title ?? ''))?.index ?? null);
  /** Picked by hand: shown, and remembered for this show or film. */
  function pickSub(index: number | null) {
    subPicked = true;
    setSubtitle(index);
    if (res && index != null) res.subtitlePick = index;
    const track = res?.subtitles.find((s) => s.index === index);
    if (item) void api.choice({ id: item.id, subtitlesOff: index == null, subtitleTrack: track && { index: track.index, language: track.language, title: track.title, forced: track.forced } }).catch(() => {});
    note(index == null ? 'Subtitles off' : `Subtitles: ${track?.title ?? (track?.language ?? 'on').toUpperCase()}`);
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
    if (nv && res) {
      nativeSubtitle(index);
      return;
    }
    if (wireless && res) {
      void airSubtitle(index);
      return;
    }
    showTextTrack(false);
    if (index == null || !res) return;
    const track = res.subtitles.find((s) => s.index === index);
    if (!track) return;
    const url = `/api/subs/${res.session}/${index}?look=${lookKey}&synced=${track.synced ?? ''}`;
    // The stream's clock starts at res.offset of the film; a delay shows lines later.
    const timeOffset = res.offset - subDelay;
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

  /** The subtitle inside an AirPlay stream, shown by the TV. */
  function showTextTrack(on: boolean) {
    if (native || !video?.textTracks) return;
    for (const t of Array.from(video.textTracks)) if (t.kind === 'subtitles' || t.kind === 'captions') t.mode = on ? 'showing' : 'disabled';
  }
  async function airSubtitle(index: number | null) {
    if (!res) return;
    const track = index == null ? null : res.subtitles.find((s) => s.index === index);
    if (!track) {
      showTextTrack(false);
      return;
    }
    if (track.image || res.mode === 'server') {
      showTextTrack(false);
      app.notify(track.image ? 'Picture subtitles can’t be shown over AirPlay.' : 'Subtitles can’t be shown over AirPlay at this quality.');
      return;
    }
    if (res.mode === 'direct') {
      // A plain file has nowhere to put them: carry on from here as a stream that does.
      subPicked = true;
      await startStream(video.currentTime, res.audio);
      return;
    }
    const src = new URL(res.tvUrl.replace('index.m3u8', `master.m3u8?sub=${track.index}&shift=${(subDelay - res.offset).toFixed(2)}`), location.href).href;
    if (video.src !== src) {
      const at = video.currentTime;
      const wasPaused = video.paused && !loading;
      video.src = src;
      video.addEventListener('loadedmetadata', () => {
        if (at > 0) video.currentTime = at;
        showTextTrack(true);
      }, { once: true });
      applyRate();
      if (!wasPaused) await video.play().catch(() => (paused = true));
    }
    showTextTrack(true);
  }

  /** Native player: embedded tracks of a direct-played file switch in place; otherwise the server's subtitle file is side-loaded. */
  function nativeSubtitle(index: number | null) {
    if (!nv || !res) return;
    // (One found online isn't in the file.)
    if (res.mode === 'direct' && (index == null || index < 1000) && !nv.next?.subtitleUrl) {
      nv.selectText(index == null ? -1 : res.subtitles.findIndex((s) => s.index === index));
      return;
    }
    const track = index == null ? null : res.subtitles.find((s) => s.index === index);
    if (track?.image) {
      app.notify('Picture subtitles need direct play on this TV.', 'error');
      subIndex = null;
      return;
    }
    // Reopen at the same spot with the subtitle file alongside (the remux keeps running).
    const at = video.currentTime;
    nv.next = { ...nv.next, subtitleUrl: track && (res.mode !== 'direct' || track.index >= 1000) ? `/api/subs/${res.session}/${track.index}?shift=${(subDelay - res.offset).toFixed(2)}` : null, subtitleMime: 'text/x-ssa', textOrder: track && res.mode === 'direct' && track.index < 1000 ? res.subtitles.findIndex((s) => s.index === index) : -1 };
    nv.src = res.url;
    nv.currentTime = at;
    if (!paused) void nv.play();
  }

  /** Size, colour, style and height are written into the file by the server: a new look is a new URL. */
  const lookKey = $derived([app.settings?.subtitleScale, app.settings?.subtitleColor, app.settings?.subtitleStyle, app.settings?.subtitlePosition, app.settings?.subtitleBold].join('-'));
  async function setLook(patch: Record<string, unknown>) {
    await app.save(patch);
    if (subIndex != null) setSubtitle(subIndex);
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
    if (trailer) {
      if (duration) void api.progress(trailer.id, offset + (video?.currentTime ?? 0), duration, state, true).catch(() => {});
      return;
    }
    if (!item || !duration) return;
    const it = item;
    // Trying out a scene isn't watching.
    if (making && state === 'playing') state = 'paused';
    void api.progress(it.id, making?.at ?? offset + (video?.currentTime ?? 0), duration, state).then((r) => {
      if (r?.hint) app.notify(r.hint);
      if (r && (r.ticket || r.review)) app.review = { item: r.show ?? it, ticket: r.ticket ?? null, rate: r.review, season: r.season, whole: r.whole };
    }).catch(() => {});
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
    ms.setActionHandler('play', () => (together ? toggle() : void video.play()));
    ms.setActionHandler('pause', () => (together ? toggle() : video.pause()));
    ms.setActionHandler('seekbackward', () => skip(-(app.settings?.seekBack ?? 10)));
    ms.setActionHandler('seekforward', () => skip(app.settings?.seekForward ?? 30));
    try { ms.setActionHandler('seekto', (d) => d.seekTime != null && seek(d.seekTime)); } catch {}
  }

  // ---------------- control ----------------

  function toggle() {
    if (blocked) playHere();
    if (together) {
      if (!blocked || lobby) void room.act(room.p!.playing ? 'pause' : 'play');
      return;
    }
    if (video.paused) video.play();
    else video.pause();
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
    if (!together) return go(t);
    wentAt = -1e9;
    await room.act('seek', { position: t });
  }
  async function go(t: number) {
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

  /** Shows the controls, for a moment: a remote or a finger needs longer than a mouse, which brings them back by moving. */
  function poke(ms = 3200) {
    linger = ms;
    controls = true;
    rest();
  }
  let linger = 3200;
  const busy = $derived(stopped || !!sheet || scrubbing != null || writing != null);
  function rest(ms = linger) {
    clearTimeout(hideTimer);
    hideTimer = window.setTimeout(() => { if (!busy) controls = false; }, ms);
  }
  // The film goes on, or a menu closed: nothing else would put them away.
  $effect(() => {
    if (!busy) untrack(() => controls && rest(tv.on || !matchMedia('(hover: hover)').matches ? 3200 : 1400));
  });
  let mouse = '';
  function onMouse(e: PointerEvent) {
    // Browsers also report a move when only the page under a resting cursor changed.
    const at = `${e.screenX} ${e.screenY}`;
    if (e.pointerType !== 'mouse' || at === mouse) return;
    mouse = at;
    poke((e.target as Element).closest?.('.topbar, .bottom, .center button, .sheet, .upnext') ? 3200 : 1400);
  }

  function close() {
    fullscreen.exit();
    session.end();
    if (party) room.leave();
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

  function pickAudio(index: number) {
    if (nv && res?.mode === 'direct') {
      // Native direct play: switch inside the file, no new stream.
      nv.selectAudio(res.audioTracks.findIndex((a) => a.index === index));
      res = { ...res, audio: index };
      rememberAudio(index);
      return;
    }
    rememberAudio(index);
    void startStream(now, index);
  }
  function rememberAudio(index: number) {
    const t = res?.audioTracks.find((a) => a.index === index);
    if (item && t) void api.choice({ id: item.id, audioTrack: { index: t.index, language: t.language, title: t.title } }).catch(() => {});
  }

  function playNext(auto = false) {
    if (!nextEp) return;
    clearTimeout(upNextTimer);
    if (together) {
      upNext = null;
      void room.act('next', { itemId: nextEp.id, byItself: auto });
      return;
    }
    session.run = auto ? session.run + 1 : 0;
    session.continued = true;
    const more = shuffle ? `&shuffle=${encodeURIComponent(shuffle)}` : list ? `&list=${encodeURIComponent(list)}` : '';
    app.navigate(`/play/${encodeURIComponent(nextEp.id)}?start=0${more}`, true);
  }
  /** The next title starts by itself, unless a few already did with nobody around. */
  function autoNext() {
    if (together) return playNext(true);
    const after = app.settings?.stillWatchingAfter ?? 3;
    if (after > 0 && session.run >= after) {
      upNext = null;
      still = true;
      video.pause();
      if (tv.on) setTimeout(() => focus.pageChanged(), 60);
    } else playNext(true);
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
      if (d / pinchStart > 1.25 && !fill) { fill = true; pinchStart = 0; }
      if (d / pinchStart < 0.8 && fill) { fill = false; pinchStart = 0; }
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
      if (e.pointerType === 'mouse') toggleFs();
      else if (x < 0.4) skip(-(app.settings?.seekBack ?? 10));
      else if (x > 0.6) skip(app.settings?.seekForward ?? 30);
      else toggle();
      return;
    }
    if (e.pointerType === 'mouse') {
      // A mouse clicks to pause and double-clicks for full screen, as everywhere else.
      lastTap = t;
      tapTimer = window.setTimeout(toggle, 230);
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
    if (e.pointerType === 'mouse') {
      const b = bar.getBoundingClientRect();
      hover = Math.max(0, Math.min(1, (e.clientX - b.left) / b.width)) * duration;
    }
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
    if (making) return;
    if (markable && !video.seeking) marks.pass(offset + local, !intro && !document.hidden);
    // Skip intro by itself when asked to.
    if (marker && skips && !scrubbing) {
      skipped = `${id} ${marker.start}`;
      seek(marker.end);
    }
    // This show's endings too: on to what's behind them, or to the next episode.
    if (marker?.kind === 'credits' && !party && res?.choice?.skipIntro && !session.sleepAtEnd && !still && !scrubbing) {
      if (!marker.final) seek(marker.end);
      else if (nextEp && !left) {
        left = true;
        autoNext();
        return;
      }
    }
    // Up next card over the end credits.
    const secs = app.settings?.upNextSeconds ?? 10;
    const creditsStart = res?.markers.find((m) => m.kind === 'credits' && m.final)?.start ?? duration - 25;
    if (nextEp && secs > 0 && upNext == null && !(together && (room.p!.stay || !room.run)) && !still && !session.sleepAtEnd && now >= creditsStart && duration > 0) {
      upNext = secs;
      const tick = () => {
        if (upNext == null) return;
        if (upNext <= 1) autoNext();
        else {
          upNext -= 1;
          upNextTimer = window.setTimeout(tick, 1000);
        }
      };
      upNextTimer = window.setTimeout(tick, 1000);
    }
  }

  function onPlay() {
    paused = false;
    // Headphones or the system pressed play: for everyone, or not at all.
    if (together && holding && !loading && !room.p!.playing && !blocked) void room.act('play');
    if (!together && !making) poke();
    report('playing');
  }
  function onPause() {
    paused = true;
    if (!making && (!together || !room.p!.playing)) controls = true;
    report('paused');
    // Likewise pause. A phone that was locked pauses too, and that is nobody's wish.
    if (together && !holding && room.run && !loading && !restarting && !video.ended && (!document.hidden || document.pictureInPictureElement)) void room.act('pause');
  }
  function onPlaying() { loading = false; firstFrame = true; }
  function onSize() { vw = video.videoWidth; vh = video.videoHeight; }
  async function searchSubs() {
    if (!item) return;
    sheet = 'subsearch';
    subFound = null;
    subErr = '';
    subSetup = false;
    const lang = subLang;
    try {
      const found = await api.subSearch(item.id, lang);
      if (lang === subLang) subFound = found;
    } catch (e) {
      if (lang !== subLang) return;
      subSetup = e instanceof ApiError && e.status === 409;
      subErr = (e as Error).message;
      subFound = [];
    }
  }

  async function takeSub(r: SubResult) {
    if (!res || subBusy) return;
    subBusy = r.id;
    try {
      const track = await api.subFetch(res.session, r.id);
      res = { ...res, subtitles: [...res.subtitles, track] };
      pickSub(track.index);
      sheet = '';
      void autoSync(track.index, true);
    } catch (e) {
      subErr = (e as Error).message;
    } finally {
      subBusy = '';
    }
  }

  function replaceSub(track: SubtitleTrack) {
    if (!res) return;
    res = { ...res, subtitles: res.subtitles.map((s) => (s.index === track.index ? track : s)) };
    if (subIndex !== track.index) return;
    if (subDelay !== 0) setSubDelay(0);
    setSubtitle(track.index);
  }

  /** Lines the subtitle up with the film's sound; quiet: a downloaded one, checked without being asked. */
  async function autoSync(index: number, quiet = false) {
    if (!res || syncing != null) return;
    const id = playId;
    syncing = index;
    if (!quiet) note('Listening to the film…');
    try {
      const track = await api.subSync(res.session, index);
      if (id !== playId) return;
      replaceSub(track);
      note(Math.abs(track.synced ?? 0) < 0.1 ? 'Subtitles match the sound' : `Subtitles moved ${secs(track.synced ?? 0)}`);
    } catch (e) {
      if (!quiet && id === playId) app.notify((e as Error).message, 'error');
    } finally {
      syncing = null;
    }
  }
  async function undoSync(index: number) {
    if (!res) return;
    try {
      replaceSub(await api.subSync(res.session, index, true));
      note('Original subtitle timing');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const secs = (v: number) => `${v > 0 ? '+' : '−'}${Math.abs(v).toFixed(1)} s`;

  /** Night mode / Clear voices: the server applies them, so the stream restarts where it is. */
  async function soundFx(patch: { nightMode?: boolean; clearVoices?: boolean }) {
    await app.save(patch);
    const at = now;
    const wasPaused = paused;
    await startStream(at, res?.audio);
    if (wasPaused) video.pause();
  }

  /** A trailer ended or was skipped: the next one, else the film. */
  async function nextTrailer(all = false) {
    if (!trailer) return;
    if (all) trailers = [];
    const next = trailers[0];
    if (next) {
      trailers = trailers.slice(1);
      trailer = next;
      await startStream(0);
      return;
    }
    trailer = null;
    res = null;
    await startStream(featureStart);
  }

  function onEnded() {
    if (making) return;
    if (trailer) {
      void nextTrailer();
      return;
    }
    if (res && (res.mode === 'remux' || res.mode === 'transcode') && now < duration - 10) return; // still being made
    report('stopped');
    if (still) return;
    if (together) {
      // The talk can go on after the film.
      if (nextEp && !room.p!.stay && (app.settings?.upNextSeconds ?? 10) > 0) autoNext();
      controls = true;
      return;
    }
    if (session.sleepAtEnd) {
      session.setSleep(0);
      app.notify('Sleep timer: stopped here. Good night.');
      close();
    } else if (nextEp && (app.settings?.upNextSeconds ?? 10) > 0) autoNext();
    else close();
  }

  // ---------------- volume, speed, sleep, chapters ----------------

  function note(text: string) {
    osd = { text, id: Date.now() };
    clearTimeout(osdTimer);
    osdTimer = window.setTimeout(() => (osd = null), 1100);
  }
  $effect(() => {
    const level = session.level;
    const muted = session.muted;
    if (!native && volumeOk && video) {
      video.volume = level;
      video.muted = muted;
    }
  });
  function changeVolume(by: number) {
    if (!volumeOk) return;
    session.setVolume(session.volume + by);
    note(`Volume ${Math.round(session.volume * 100)}%`);
  }
  function toggleMute() {
    if (!volumeOk) return;
    session.setMuted(!session.muted);
    note(session.muted ? 'Muted' : `Volume ${Math.round(session.volume * 100)}%`);
  }

  const speeds = [0.5, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2];
  function applyRate() {
    if (native || trailer) return;
    // defaultPlaybackRate too: a new source resets the rate to it.
    video.defaultPlaybackRate = video.playbackRate = making ? 1 : rate;
  }
  function setRate(v: number, say = false) {
    rate = v;
    applyRate();
    if (say) note(v === 1 ? 'Normal speed' : `${v}×`);
    if (item) void api.choice({ id: item.id, speed: v }).catch(() => {});
  }
  function stepRate(by: number) {
    if (native || party) return;
    const i = speeds.reduce((best, v, k) => (Math.abs(v - rate) < Math.abs(speeds[best] - rate) ? k : best), 0);
    setRate(speeds[Math.max(0, Math.min(speeds.length - 1, i + by))], true);
  }

  function setSubDelay(v: number) {
    subDelay = Math.round(v * 10) / 10;
    const at = offset - subDelay;
    if (subs) {
      (subs as JASSUB & { timeOffset: number }).timeOffset = at;
      subs.setCurrentTime(video.paused, video.currentTime + at);
    }
    if (pgs) pgs.timeOffset = at;
    if (wireless && subIndex != null) later(() => setSubtitle(subIndex));
    if (nv && subIndex != null && res?.mode !== 'direct') later(() => nativeSubtitle(subIndex));
    if (item) void api.choice({ id: item.id, subDelay }).catch(() => {});
  }
  // The server shifts the sound, so the stream restarts where it is, once the stepping is over.
  function setAudioDelay(v: number) {
    audioDelay = Math.round(v * 100) / 100;
    if (item) void api.choice({ id: item.id, audioDelay }).catch(() => {});
    later(restart);
  }
  let laterTimer = 0;
  function later(fn: () => unknown) {
    clearTimeout(laterTimer);
    laterTimer = window.setTimeout(fn, 700);
  }
  async function restart() {
    const wasPaused = paused;
    await startStream(offset + video.currentTime, res?.audio);
    if (wasPaused) video.pause();
  }
  function setQuality(q: string) {
    quality = q;
    void restart();
  }

  const chapters = $derived(res?.chapters ?? []);
  const chapterAt = (t: number) => {
    let at = -1;
    for (let i = 0; i < chapters.length && chapters[i].start <= t + 0.5; i++) at = i;
    return at;
  };
  const chapterName = (i: number) => chapters[i]?.title ?? `Chapter ${i + 1}`;
  function chapter(by: number) {
    if (!chapters.length) return;
    const i = chapterAt(now);
    // Back goes to this chapter's start first, like a track on a record.
    const to = by > 0 ? i + 1 : now - (chapters[i]?.start ?? 0) > 5 ? i : i - 1;
    if (to >= chapters.length) return;
    const n = Math.max(0, to);
    void seek(chapters[n].start);
    note(chapterName(n));
  }

  const nameOf = (x?: { title?: string | null; language?: string | null; codec: string } | null) => (x ? `${x.title ?? (x.language ?? 'Unknown').toUpperCase()} · ${x.codec.toUpperCase()}` : null);
  /** For a report: how it is playing right now. */
  const playing = $derived({ mode: res?.mode, audio: nameOf(res?.audioTracks.find((a) => a.index === res?.audio)), subtitle: nameOf(curSub), error: error || null });
  const canReport = $derived(!trailer && !id.startsWith('extra:') && !!item);
  function wrong() {
    wrongAt = res && !error ? now : null;
    sheet = 'report';
  }

  function toggleFs() {
    if (!fsOk) return;
    if (fullscreen.on) fullscreen.exit();
    else fullscreen.enter();
  }

  const sleepOptions = $derived([
    { value: 0, label: 'Off' },
    ...[15, 30, 45, 60, 90].map((v) => ({ value: v, label: `${v} minutes` })),
    { value: -1, label: item?.kind === 'episode' ? 'After this episode' : 'After this film' },
  ]);
  const sleepText = $derived(session.sleepAtEnd ? 'Sleeps at the end' : session.sleepLeft != null ? `Sleeps in ${Math.max(1, Math.ceil(session.sleepLeft / 60))} min` : '');
  function sleepTick() {
    if (paused || trailer) return;
    if (session.tick()) {
      if (together) return leaveParty();
      video.pause();
      poke();
      app.notify('Sleep timer: paused. Good night.');
    }
  }

  const shortcuts = $derived<[string, string][]>([
    ['Space or K', 'Play or pause'],
    ['← → or J L', 'Skip back or forward'],
    ['I', 'Skip the intro or credits'],
    ['Page Up, Page Down', 'Chapter back or forward'],
    ['0 to 9', 'Jump to 0% to 90%'],
    ['↑ ↓', 'Volume'],
    ['M', 'Mute'],
    ['F or double-click', 'Full screen'],
    ['C', 'Subtitles on or off'],
    ['< >', 'Slower or faster'],
    ['N', 'Next episode'],
    ...(scenes ? ([['S', 'Share a scene']] as [string, string][]) : []),
    ...(party || markable ? ([['Shift and 1 to 5', 'Throw popcorn, a tomato and so on']] as [string, string][]) : []),
    ...(markable ? ([['T', 'Leave a comment at this moment']] as [string, string][]) : []),
    ['Esc', 'Leave full screen, then the player'],
  ]);
  function toggleSubs() {
    if (subIndex != null) pickSub(null);
    else {
      const first = wantedSub() ?? res?.subtitles[0]?.index;
      if (first != null) pickSub(first);
      else note('No subtitles in this file');
    }
  }

  // ---------------- seek previews ----------------

  let previewNone = false;
  let previewBusy = false;
  async function loadFrame(t: number) {
    if (previewNone || previewBusy || trailer || native) return;
    previewBusy = true;
    try {
      const f = await api.preview(id, t);
      if (f) frame = f;
      else {
        // None (yet): the server may still be fetching its index, so ask again in a while.
        frame = null;
        previewNone = true;
        setTimeout(() => (previewNone = false), 8000);
      }
    } catch {
      previewNone = true;
    } finally {
      previewBusy = false;
    }
    const at = scrubbing ?? hover;
    if (at != null && Math.abs(at - t) > 5) void loadFrame(at);
  }
  const pointAt = $derived(scrubbing ?? hover);
  $effect(() => {
    if (pointAt != null) void loadFrame(pointAt);
  });

  const progress = $derived(duration ? now / duration : 0);
  const bufferedFrac = $derived(duration ? Math.min(1, buffered / duration) : 0);
</script>

<div class="house" class:party-side={together && room.open && !under} class:party-under={together && room.open && under}>
<div
  class="player"
  class:native
  class:hide-ui={!controls || intro || !!count || !!making}
  class:making
  bind:this={stage}
  bind:clientWidth={sw}
  bind:clientHeight={sh}
  onpointermove={onMouse}
  onpointerleave={(e) => { if (e.pointerType === 'mouse') rest(150); }}
  onpointerdowncapture={() => (session.run = 0)}
  onwheel={(e) => { if (!sheet && !making) changeVolume(e.deltaY < 0 ? 0.05 : -0.05); }}
  role="application"
  aria-label="Player"
>
  {#if !native}
  <!-- svelte-ignore a11y_media_has_caption -->
  <video
    bind:this={video}
    class:fill
    playsinline
    {...{ 'x-webkit-airplay': 'allow' }}
    preload="auto"
    onplay={onPlay}
    onpause={onPause}
    onwaiting={() => { loading = true; if (together && room.run && !video.seeking) room.stats.stalls++; }}
    onplaying={onPlaying}
    onloadedmetadata={onSize}
    onresize={onSize}
    oncanplay={() => (loading = false)}
    ontimeupdate={onTime}
    onended={onEnded}
  ></video>
  {/if}

  <div class="touch" onpointerdown={onDown} onpointermove={onMove} onpointerup={onUp} onpointercancel={onUp} role="presentation"></div>

  {#if ripple}
    {#key ripple.id}
      <div class="ripple {ripple.side}"><span>{ripple.text}</span></div>
    {/key}
  {/if}

  {#if osd}
    {#key osd.id}<div class="osd" role="status">{osd.text}</div>{/key}
  {/if}

  {#if matteBar > 0 && matte !== 'black'}
    <div class="matte {matte}" style="--bar: {matteBar * 100}%" aria-hidden="true"><i></i><i></i></div>
  {/if}
  {#if grain !== 'off' && !intro}
    <div class="grain {grain}" aria-hidden="true"></div>
  {/if}

  {#if trailer}
    <div transition:fold class="preshow" class:dim-ui={!controls}>
      <span class="label">Coming soon{preTotal > 1 ? ` · ${preTotal - trailers.length} of ${preTotal}` : ''}</span>
      <div class="pbtns">
        {#if trailers.length}<button transition:fold class="btn glass small" onclick={() => nextTrailer()}>Next trailer</button>{/if}
        <button class="btn glass small" onclick={() => nextTrailer(true)}>Skip pre-show</button>
      </div>
    </div>
  {/if}

  {#if intro && item && !trailer}
    <ProjectorIntro {video} {title} ready={firstFrame} ondone={() => { intro = false; controls = false; }} />
  {/if}

  {#if loading && !error && !intro}
    <div transition:fold class="spinner" aria-label="Loading"><span></span></div>
  {/if}

  {#if together}
    {#if blocked}
      <button in:appear class="tap btn primary" onclick={() => { playHere(); follow(); }}><Icon name="play" size={18} />Tap to watch</button>
    {:else if count}
      {#key count}<div class="count" aria-live="assertive"><svg viewBox="0 0 100 100" aria-hidden="true"><circle cx="50" cy="50" r="46" /><circle class="sweep" cx="50" cy="50" r="46" pathLength="1" /></svg><b>{count}</b></div>{/key}
    {:else if under && room.open}<!-- the panel says it -->
    {:else if waits.length}<div transition:fold class="pnote" role="status">Waiting for <b translate="no">{waits.join(', ')}</b></div>
    {:else if lobby}<div transition:fold class="pnote" role="status">Press play when everyone is here</div>{/if}
    {#if said}{#key said.id}<div class="osd" role="status"><span translate="no">{said.who}</span> <span>{said.what}</span></div>{/key}{/if}
    {#if room.air}<HouseShow />{/if}
    {#if !room.open}<PartyBubbles />{/if}
  {/if}

  {#if markable}
    {#if marks.ready}<HouseShow bus={marks} />{/if}
    <MarkBubbles high={controls && !intro} />
  {/if}

  {#if error}
    <div transition:fold class="err panel">
      <p>{error}</p>
      <div class="ebtns">
        <button class="btn" onclick={close}>Back</button>
        {#if canReport}<button transition:fold class="btn ghost" onclick={wrong}><Icon name="flag" size={18} />Report it</button>{/if}
      </div>
    </div>
  {/if}

  <div class="ui">
    <div class="topbar">
      <button class="btn round glass" onclick={close} aria-label="Close"><Icon name="back" /></button>
      <div class="ttl">
        <span class="t label" translate="no">{title}</span>
        {#if subtitle}<span transition:fold class="s">{subtitle}</span>{/if}
      </div>
      {#if scenes && app.size === 'compact'}<button transition:fold class="btn round glass" onclick={makeScene} aria-label="Share a scene"><Icon name="scissors" size={20} /></button>{/if}
      {#if sleepText}<span transition:fold class="sleep">{sleepText}</span>{/if}
      {#if together}<button transition:fold class="btn glass pbtn" onclick={() => room.show(!room.open)} aria-label="Watch party" title="Watch party" aria-expanded={room.open}><Icon name="people" size={19} />{room.p!.members.filter((m) => m.here).length}{#if room.unread}<i class="new">{room.unread}</i>{/if}</button>{/if}
      {#if airplay}<button transition:fold class="btn round glass" onclick={showAirplay} aria-label="AirPlay"><Icon name="tv" /></button>{/if}
      {#if pipOk}<button transition:fold class="btn round glass" onclick={pip} aria-label="Picture in Picture"><Icon name="pip" /></button>{/if}
      {#if canReport && !error}<button transition:fold class="btn round glass" onclick={wrong} aria-label="Something’s wrong" title="Something’s wrong"><Icon name="flag" /></button>{/if}
    </div>

    {#if !error}
    <div class="center">
      <button class="cbtn" onclick={() => skip(-(app.settings?.seekBack ?? 10))} aria-label="Back {app.settings?.seekBack ?? 10} seconds">
        <Icon name="replay" size={30} /><small>{app.settings?.seekBack ?? 10}</small>
      </button>
      <button class="cbtn main" onclick={toggle} aria-label={stopped ? 'Play' : 'Pause'}>
        <Icon name={stopped ? 'play' : 'pause'} size={40} />
      </button>
      <button class="cbtn" onclick={() => skip(app.settings?.seekForward ?? 30)} aria-label="Forward {app.settings?.seekForward ?? 30} seconds">
        <span class="flip"><Icon name="replay" size={30} /></span><small>{app.settings?.seekForward ?? 30}</small>
      </button>
    </div>
    {/if}

    <div class="bottom">
      {#if marker && !skips}
        <button transition:fold class="btn skipm" onclick={() => seek(marker!.end)}>{marker.label}</button>
      {/if}
      {#if together && !room.open}<div transition:fold class="throws"><HouseRow onpick={(k) => room.throw(k)} /></div>{/if}
      {#if markable && reacting}<div transition:fold class="marks"><MarkBar onthrow={leave} onlist={() => (sheet = 'marks')} place={here} bind:writing /></div>{/if}
      <div class="seek">
        <span class="time">{fmtTime(now)}</span>
        <div class="bar" bind:this={bar} onpointerdown={barDown} onpointermove={barMove} onpointerup={barUp} onpointercancel={barUp} onpointerleave={() => { hover = null; }} role="slider" aria-valuemin={0} aria-valuemax={duration} aria-valuenow={now} aria-label="Position" tabindex="0">
          <div class="track">
            <div class="buf" style="width: {bufferedFrac * 100}%"></div>
            <div class="fill" style="width: {progress * 100}%"></div>
            {#each res?.markers ?? [] as m}
              <div class="mk" style="left: {(m.start / duration) * 100}%; width: {((m.end - m.start) / duration) * 100}%"></div>
            {/each}
            {#each chapters.slice(1) as c}<i class="ch" style="left: {(c.start / duration) * 100}%"></i>{/each}
          </div>
          {#each dots as x (x)}<i class="dot" style="left: {x}%" aria-hidden="true"></i>{/each}
          <div class="knob" class:big={scrubbing != null} style="left: {progress * 100}%"></div>
          {#if pointAt != null && duration}
            {@const c = chapterAt(pointAt)}
            <div transition:fold class="bubble" class:pic={!!frame} style="left: clamp({frame ? 112 : 30}px, {(pointAt / duration) * 100}%, calc(100% - {frame ? 112 : 30}px))">
              {#if frame}
                {#if frame.width}
                  <span class="shot" style="height: {(200 * frame.height) / frame.width}px"><i style="width: {frame.width}px; height: {frame.height}px; background: url({frame.url}) -{frame.x}px -{frame.y}px; transform: scale({200 / frame.width})"></i></span>
                {:else}
                  <img class="shot" src={frame.url} alt="" />
                {/if}
              {/if}
              {#if c >= 0}<span transition:fold class="chname">{chapterName(c)}</span>{/if}
              <span>{fmtTime(pointAt)}</span>
            </div>
          {/if}
        </div>
        <span class="time">−{fmtTime(Math.max(0, duration - now))}</span>
      </div>
      <div class="tools">
        {#if (res?.audioTracks.length ?? 0) > 0 && !trailer}
          <button transition:fold class="btn ghost" onclick={() => { sheet = 'audio'; }}><Icon name="audio" size={20} />{#if app.size !== 'compact'}Audio{/if}</button>
        {/if}
        {#if (canCast || airplay) && !trailer && !party}
          <button transition:fold class="btn ghost" onclick={() => { video.pause(); casting = true; }}><Icon name="tv" size={20} />{#if app.size !== 'compact'}Play on…{/if}</button>
        {/if}
        {#if res && !trailer && item && !id.startsWith('extra:')}
          <button transition:fold class="btn ghost" class:on={subIndex != null} onclick={() => { sheet = 'subs'; }}><Icon name="subtitles" size={20} />{#if app.size !== 'compact'}Subtitles{/if}</button>
        {/if}
        {#if chapters.length && !trailer}
          <button transition:fold class="btn ghost" onclick={() => { sheet = 'chapters'; }} aria-label="Chapters"><Icon name="queue" size={20} />{#if app.size === 'regular'}Chapters{/if}</button>
        {/if}
        {#if scenes && app.size !== 'compact'}
          <button transition:fold class="btn ghost" onclick={makeScene} aria-label="Share a scene" title="Share a scene (S)"><Icon name="scissors" size={20} />{#if app.size === 'regular'}Scene{/if}</button>
        {/if}
        {#if markable}
          <button transition:fold class="btn ghost" class:on={reacting} onclick={() => { reacting = !reacting; writing = null; if (reacting) marks.ready = true; }} aria-label="React" title="React" aria-expanded={reacting}><Icon name="react" size={20} />{#if app.size === 'regular'}React{/if}</button>
        {/if}
        <button class="btn ghost" onclick={() => { fill = !fill; nv?.setFill(fill); }} aria-label={fill ? 'Fit' : 'Fill'}><Icon name="fill" size={20} />{#if app.size === 'regular'}{fill ? 'Fit' : 'Fill'}{/if}</button>
        {#if !trailer}
          <button transition:fold class="btn ghost" class:on={rate !== 1 || !!sleepText} onclick={() => { sheet = 'options'; }} aria-label="Playback options"><Icon name="sort" size={20} />{#if app.size === 'regular'}{rate !== 1 ? `${rate}×` : 'Options'}{/if}</button>
        {/if}
        {#if res}<span transition:fold class="mode" title={res.reason}>{res.mode === 'direct' ? 'Direct play' : res.mode === 'remux' ? 'Direct stream' : 'Converting'}</span>{/if}
        <span class="space"></span>
        {#if volumeOk}
          <div transition:fold class="vol">
            <button class="btn ghost" onclick={toggleMute} aria-label={session.muted ? 'Unmute' : 'Mute'}><Icon name={session.muted || session.volume === 0 ? 'mute' : 'audio'} size={20} /></button>
            <input type="range" min="0" max="100" value={session.muted ? 0 : Math.round(session.volume * 100)} oninput={(e) => session.setVolume(Number(e.currentTarget.value) / 100)} style="--v: {session.muted ? 0 : session.volume * 100}%" aria-label="Volume" tabindex="-1" />
          </div>
        {/if}
        {#if fsOk}
          <button transition:fold class="btn ghost" onclick={toggleFs} aria-label={fs ? 'Leave full screen' : 'Full screen'} title={fs ? 'Leave full screen (F)' : 'Full screen (F)'}><Icon name={fs ? 'shrink' : 'expand'} size={20} /></button>
        {/if}
      </div>
    </div>
  </div>

  {#if !making && !trailer}<Company />{/if}

  {#if making}
    <SceneMaker {id} at={making.at} {duration} clock={() => offset + video.currentTime} far={remade} show={stand} play={(on) => { if (on) void video.play().catch(() => {}); else video.pause(); }} onshare={shareScene} onclose={sceneDone} />
  {/if}

  <!-- Without the controls it comes up by itself for a moment; with them it's above the seek bar. -->
  {#if marker && !skips && !controls && !intro && !making && upNext == null && !(marker.final && nextEp) && now - marker.start < 10}
    <button transition:fold class="btn skipm alone" onclick={() => seek(marker!.end)}>{marker.label}</button>
  {/if}

  {#if upNext != null && nextEp}
    <div class="upnext panel" out:shrinkOut>
      <span class="label kicker">Up next in {upNext}</span>
      <span class="ntitle" translate="no">{nextEp.kind === 'episode' ? `${shuffle ? `S${nextEp.season ?? '?'} ` : ''}E${nextEp.index} · ` : ''}{nextEp.title}</span>
      <div class="nbtns">
        <button class="btn primary" onclick={() => playNext()}><Icon name="play" size={16} />Play now</button>
        <button class="btn ghost" onclick={() => { clearTimeout(upNextTimer); upNext = null; nextEp = null; if (together) void room.act('stay'); }}>Cancel</button>
      </div>
    </div>
  {/if}

  {#if still && nextEp}
    <div transition:fold class="ask">
      <div class="upnext panel">
        <span class="label kicker">Still watching?</span>
        <span class="ntitle" translate="no">{nextEp.kind === 'episode' ? `E${nextEp.index} · ` : ''}{nextEp.title}</span>
        <div class="nbtns">
          <button class="btn primary" onclick={() => playNext()}><Icon name="play" size={16} />Keep watching</button>
          <button class="btn ghost" onclick={close}>That’s enough</button>
        </div>
      </div>
    </div>
  {/if}

  {#if recap && item}
    {@const prev = recap.episode}
    <div transition:fold class="ask">
      <div class="upnext recap panel">
        <span class="label kicker">Previously</span>
        <span class="rtitle" translate="no">{item.parentTitle}</span>
        <div class="rrow">
          {#if prev.poster}<img transition:fold src={prev.poster} alt="" />{/if}
          <div>
            <span class="ntitle" translate="no">S{prev.season ?? '?'} · E{prev.index ?? '?'} · {prev.title}</span>
            <p class="dim" translate="no">{prev.overview ?? ''}</p>
          </div>
        </div>
        <div class="nbtns">
          <button class="btn primary" onclick={() => recapDone?.(true)}><Icon name="play" size={16} />Play S{item.season ?? '?'} E{item.index ?? '?'}</button>
          {#if (prev.duration ?? 0) > 300}
            <button transition:fold class="btn" onclick={() => { session.continued = true; app.navigate(`/play/${encodeURIComponent(prev.id)}?start=${Math.round((prev.duration ?? 0) - 210)}`, true); }}>See how it ended first</button>
          {/if}
          <button class="btn ghost" onclick={close}>Back</button>
        </div>
      </div>
    </div>
  {/if}
</div>

{#if together && room.open}<PartyPanel onleave={leaveParty} waits={under ? waits : []} lobby={under && lobby} />{/if}
</div>

{#if (canCast || airplay) && item}
  <CastSheet open={casting} {item} position={now} apps={!item.id.startsWith('local-')} air={airplay ? () => { casting = false; showAirplay(); void video.play().catch(() => {}); } : undefined}
    how={{ audio: res?.audio, subtitle: subIndex, subtitlesOff: subIndex == null, subDelay, audioDelay, quality, shuffle, list }}
    ongcast={close} onclose={() => { casting = false; if (castOn) close(); }} oncast={() => { report('paused'); castOn = true; }} />
{/if}

<ReportSheet open={sheet === 'report'} onclose={() => (sheet = '')} {id} title={[title, item?.kind === 'episode' ? subtitle : ''].filter(Boolean).join(' · ')} at={wrongAt} first={error ? 'broken' : null} {playing} />

<Sheet open={sheet === 'audio'} onclose={() => (sheet = '')} title="Audio">
  <div class="group panel afx">
    <Toggle label="Night mode" hint="Loud scenes down, quiet dialogue up." checked={!!app.settings?.nightMode} onchange={(v) => soundFx({ nightMode: v })} />
    <Toggle label="Clear voices" hint="Lifts the dialogue." checked={!!app.settings?.clearVoices} onchange={(v) => soundFx({ clearVoices: v })} />
    {#if res && res.mode !== 'server'}
      <Stepper label="Audio delay" hint="Up if the sound comes before the picture, down if it lags behind." value={audioDelay} step={0.05} min={-10} max={10} format={(v) => (v === 0 ? 'In sync' : `${v > 0 ? '+' : '−'}${Math.round(Math.abs(v) * 1000)} ms`)} onchange={setAudioDelay} />
    {/if}
  </div>
  <div class="opts">
    {#each res?.audioTracks ?? [] as a}
      <button class="opt" class:on={a.index === res?.audio} onclick={() => { sheet = ''; pickAudio(a.index); }}>
        <span translate="no">{a.title ?? (a.language ?? 'Unknown').toUpperCase()} <span class="dim">· {a.codec.toUpperCase()} {a.channels > 2 ? `${a.channels - 1}.1` : a.channels === 2 ? 'stereo' : 'mono'}</span></span>
        {#if a.index === res?.audio}<Icon name="check" size={18} />{/if}
      </button>
    {/each}
  </div>
</Sheet>

<Sheet open={sheet === 'chapters'} onclose={() => (sheet = '')} title="Chapters">
  <div class="opts">
    {#each chapters as c, i}
      <button class="opt" class:on={i === chapterAt(now)} onclick={() => { sheet = ''; void seek(c.start); }}><span>{chapterName(i)}</span><span class="dim small">{fmtTime(c.start)}</span></button>
    {/each}
  </div>
</Sheet>

<Sheet open={sheet === 'options'} onclose={() => (sheet = '')} title="Playback">
  <div class="group panel afx">
    {#if !native && !party}<Choice label="Speed" value={rate} options={speeds.map((v) => ({ value: v, label: v === 1 ? 'Normal' : `${v}×` }))} onchange={(v) => setRate(v)} />{/if}
    <Choice label="Sleep timer" value={session.sleepChoice} options={sleepOptions} onchange={(v) => session.setSleep(v)} hint="The sound fades out before it pauses." />
    {#if res?.canConvert}
      <Choice label="Quality" value={res.quality} options={qualities} onchange={setQuality} hint="Lower it when the connection can’t keep up. Just for this title." />
    {/if}
  </div>
  {#if res}<p transition:fold class="dim small pad">{res.reason}</p>{/if}
  {#if watching.mine?.on && item && !trailer}<div class="group panel afx"><Toggle label="Show friends you’re watching this" hint={item.kind === 'episode' ? 'Goes for the whole show.' : undefined} checked={!watching.hides(item)} onchange={(on) => void watching.hide(item!, !on)} /></div>{/if}
  {#if markable}<button transition:fold class="opt find" onclick={() => (sheet = 'marks')}><span>Friends’ reactions</span><Icon name="forward" size={16} /></button>{/if}
  {#if !tv.on}<button transition:fold class="opt find" onclick={() => (sheet = 'help')}><span>Keyboard shortcuts</span><Icon name="forward" size={16} /></button>{/if}
</Sheet>

<Sheet open={sheet === 'help'} onclose={() => (sheet = '')} title="Keyboard shortcuts">
  <dl class="keys">
    {#each shortcuts as [k, what]}<dt>{k}</dt><dd>{what}</dd>{/each}
  </dl>
</Sheet>

<Sheet open={sheet === 'marks'} onclose={() => (sheet = '')} title={item?.kind === 'episode' ? 'Left in this episode' : 'Left in this film'}>
  <MarkList ongo={(at) => { sheet = ''; void seek(Math.max(0, at - 4)); }} />
</Sheet>

<Sheet open={sheet === 'subs'} onclose={() => (sheet = '')} title="Subtitles">
  <div class="opts">
    <button class="opt" class:on={subIndex == null} onclick={() => { sheet = ''; pickSub(null); }}><span>Off</span>{#if subIndex == null}<Icon name="check" size={18} />{/if}</button>
    {#each res?.subtitles ?? [] as s}
      <button class="opt" class:on={s.index === subIndex} onclick={() => { sheet = ''; pickSub(s.index); }}>
        <span translate="no">{s.title ?? (s.language ?? 'Unknown').toUpperCase()} <span class="dim">· {s.forced ? 'Forced · ' : ''}{s.image ? 'Image' : s.codec.toUpperCase()}</span></span>
        {#if s.index === subIndex}<Icon name="check" size={18} />{/if}
      </button>
    {/each}
    <button class="opt find" onclick={searchSubs}><span>Find subtitles online…</span><Icon name="search" size={18} /></button>
  </div>
  {#if subIndex != null}
    <div transition:fold class="group panel afx look">
      {#if !(nv && res?.mode === 'direct')}
        <Stepper label="Subtitle delay" hint="Up if lines come too early, down if they come too late." value={subDelay} step={0.1} min={-30} max={30} format={(v) => (v === 0 ? 'In sync' : `${v > 0 ? '+' : '−'}${Math.abs(v).toFixed(1)} s`)} onchange={setSubDelay} />
      {/if}
      {#if curSub && !curSub.image && !(nv && res?.mode === 'direct' && curSub.index < 1000)}
        <div transition:fold class="sync">
          <div class="stext">
            <span class="sl">Match to the sound</span>
            <span class="sh dim">{syncing === curSub.index ? 'Listening to parts of the film. This can take a minute.' : curSub.synced != null ? (Math.abs(curSub.synced) < 0.1 ? 'They match the sound.' : `Moved ${secs(curSub.synced)} to match the voices.`) : 'Finds the right timing by itself. Kept for next time.'}</span>
          </div>
          {#if curSub.synced != null && syncing == null}<button transition:fold class="btn small ghost" onclick={() => undoSync(curSub.index)}>Undo</button>{/if}
          <button class="btn small" disabled={syncing != null} onclick={() => autoSync(curSub.index)}>{syncing === curSub.index ? 'Listening…' : curSub.synced != null ? 'Again' : 'Sync'}</button>
        </div>
      {/if}
      {#if !nv && !res?.subtitles.find((s) => s.index === subIndex)?.image}
        <Choice label="Subtitle size" value={app.settings?.subtitleScale ?? 100} options={[75, 90, 100, 115, 130, 150].map((v) => ({ value: v, label: `${v}%` }))} onchange={(v) => setLook({ subtitleScale: v })} />
        <Choice label="Subtitle height" value={app.settings?.subtitlePosition ?? 100} options={subHeights} onchange={(v) => setLook({ subtitlePosition: v })} />
      {/if}
    </div>
  {/if}
</Sheet>

<Sheet open={sheet === 'subsearch'} onclose={() => (sheet = '')} title="Find subtitles">
  <div class="langs scroll-x" use:sideways>
    {#each subLangs as [code, name]}
      <button class="chip" class:on={subLang === code} onclick={() => { subLang = code; void searchSubs(); }}>{name}</button>
    {/each}
  </div>
  <div class="opts">
    {#if subFound == null}
      <p in:appear class="dim pad">Searching…</p>
    {:else if subErr}
      <p in:appear class="dim pad">{subErr}</p>
      {#if subSetup && app.isAdmin}<button transition:fold class="btn small" onclick={() => { sheet = ''; app.navigate('/settings/server'); }}>Open Settings</button>{/if}
    {:else if !subFound.length}
      <p in:appear class="dim pad">Nothing found in this language.</p>
    {/if}
    {#each subFound ?? [] as r (r.id)}
      <button class="opt sub" disabled={!!subBusy} onclick={() => takeSub(r)}>
        <span class="stext">
          <span class="stitle" translate="no">{r.title}</span>
          <span class="dim small">{r.provider}{r.hearingImpaired ? ' · SDH' : ''}{r.downloads ? ` · ${r.downloads.toLocaleString(locale())} downloads` : ''}</span>
        </span>
        {#if subBusy === r.id}<span in:appear class="dim small">Getting it…</span>{:else}<Icon name="download" size={18} />{/if}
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
  /* A watch party has its people and chat beside the picture, or under it on a phone held upright. */
  .house { display: contents; --party: min(340px, 38vw); --stage: calc(56.25vw + var(--safe-top)); }
  .player { transition: right 0.3s var(--ease); }
  .party-side .player { right: var(--party); }
  .party-under .player { bottom: auto; height: var(--stage); }
  .party-under video { top: var(--safe-top); height: auto; bottom: 0; }
  .party-under .center { scale: 0.72; }
  .party-under .bottom { padding-bottom: 4px; gap: 0; }
  .party-under .tools .btn { min-height: 34px; }
  .throws { align-self: flex-end; margin-bottom: 4px; padding: 3px 6px; border-radius: 999px; background: rgba(20, 20, 20, 0.6); }
  .marks { align-self: flex-end; }
  .throws :global(.row) { width: min(330px, calc(100vw - 50px)); }
  .pbtn { position: relative; display: flex; align-items: center; gap: 7px; min-height: 44px; padding: 0 14px; border-radius: 999px; font-weight: 700; font-variant-numeric: tabular-nums; }
  .new { position: absolute; top: -5px; right: -4px; min-width: 20px; height: 20px; padding: 0 6px; border-radius: 10px; display: grid; place-items: center; background: var(--accent); color: var(--on-accent); font-size: 12px; font-style: normal; font-weight: 700; }
  .pnote { position: absolute; z-index: 6; left: 50%; top: calc(50% + 62px); translate: -50% 0; max-width: calc(100% - 32px); padding: 9px 16px; border-radius: 999px; background: rgba(20, 20, 20, 0.78); font-size: 14.5px; text-align: center; pointer-events: none; }
  :global(html:has(.party-side)) { scrollbar-gutter: auto; overflow: hidden; }
  .tap { position: absolute; z-index: 9; left: 50%; top: 50%; translate: -50% -50%; }
  /* The countdown: a film leader's sweep. */
  .count { position: absolute; z-index: 7; left: 50%; top: 50%; translate: -50% -50%; width: clamp(110px, 22vmin, 190px); aspect-ratio: 1; display: grid; place-items: center; border-radius: 50%; background: rgba(0, 0, 0, 0.6); pointer-events: none; }
  .count svg { position: absolute; inset: 0; rotate: -90deg; fill: none; stroke: rgba(255, 255, 255, 0.18); stroke-width: 2; }
  .count .sweep { stroke: var(--accent); stroke-width: 3; stroke-linecap: round; stroke-dasharray: 1; animation: sweep 1s linear both; }
  .count b { font-size: clamp(50px, 11vmin, 92px); font-weight: 600; line-height: 1; font-variant-numeric: tabular-nums; animation: fade 0.18s ease-out; }
  @keyframes sweep { from { stroke-dashoffset: 1; } to { stroke-dashoffset: 0; } }
  @keyframes lights {
    from { opacity: 0; }
  }
  .player.hide-ui {
    cursor: none;
  }
  /* The native picture sits under the page; black returns behind cards and errors. */
  .player.native {
    background: transparent;
  }
  video {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: contain;
    transition: object-fit 0.3s, opacity 0.6s;
  }
  .preshow {
    position: absolute;
    z-index: 6;
    right: calc(16px + var(--safe-right, 0px));
    bottom: calc(96px + var(--safe-bottom));
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    gap: 8px;
    transition: opacity 0.4s, transform 0.4s;
  }
  .preshow .label { color: rgba(255, 255, 255, 0.75); letter-spacing: 0.18em; font-size: 11px; text-shadow: 0 1px 6px rgba(0, 0, 0, 0.7); }
  .preshow .pbtns { display: flex; gap: 8px; }
  .preshow .btn.small { min-height: 38px; padding: 0 14px; font-size: 14px; }
  .preshow.dim-ui { opacity: 0.55; transform: translateY(70px); }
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
  .making { cursor: auto; }
  .making .touch { pointer-events: none; }
  .topbar, .bottom { transition: transform 0.35s var(--ease); }
  .hide-ui .topbar { transform: translateY(-14px); }
  .hide-ui .bottom { transform: translateY(18px); }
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
  .skipm.alone { position: absolute; z-index: 2; right: calc(18px + var(--safe-right)); bottom: calc(64px + var(--safe-bottom)); margin: 0; }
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
  .osd {
    position: absolute;
    top: calc(76px + var(--safe-top));
    left: 50%;
    translate: -50% 0;
    padding: 10px 18px;
    border-radius: 999px;
    background: rgba(20, 20, 20, 0.8);
    backdrop-filter: blur(12px);
    -webkit-backdrop-filter: blur(12px);
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    pointer-events: none;
    z-index: 7;
    animation: fade 0.18s var(--ease);
  }
  .sleep { font-size: 13px; opacity: 0.8; white-space: nowrap; }
  .dot { position: absolute; top: calc(50% - 11px); width: 5px; height: 5px; translate: -50% 0; border-radius: 50%; background: #fff; box-shadow: 0 0 3px rgba(0, 0, 0, 0.8); pointer-events: none; }
  .ch { position: absolute; top: 0; bottom: 0; width: 2px; background: rgba(0, 0, 0, 0.65); }
  .bubble { display: flex; flex-direction: column; align-items: center; gap: 4px; pointer-events: none; white-space: nowrap; }
  .shot { display: block; position: relative; width: 200px; border-radius: 6px; overflow: hidden; background: #000; }
  .shot i { position: absolute; left: 0; top: 0; transform-origin: 0 0; }
  .chname { max-width: 200px; overflow: hidden; text-overflow: ellipsis; font-size: 13px; font-weight: 600; }
  .space { flex: 1; }
  .vol { display: flex; align-items: center; }
  .vol input {
    width: 96px;
    height: 24px;
    margin: 0 10px 0 -4px;
    appearance: none;
    -webkit-appearance: none;
    background: transparent;
    cursor: pointer;
  }
  .vol input::-webkit-slider-runnable-track { height: 4px; border-radius: 2px; background: linear-gradient(to right, #fff var(--v), rgba(255, 255, 255, 0.25) var(--v)); }
  .vol input::-webkit-slider-thumb { -webkit-appearance: none; width: 13px; height: 13px; margin-top: -4.5px; border-radius: 50%; background: #fff; }
  .vol input::-moz-range-track { height: 4px; border-radius: 2px; background: rgba(255, 255, 255, 0.25); }
  .vol input::-moz-range-progress { height: 4px; border-radius: 2px; background: #fff; }
  .vol input::-moz-range-thumb { width: 13px; height: 13px; border: 0; border-radius: 50%; background: #fff; }
  .ask { position: absolute; inset: 0; z-index: 8; display: grid; place-items: center; padding: 18px; background: rgba(0, 0, 0, 0.72); }
  .ask .upnext { position: static; width: min(440px, 100%); }
  .ask .recap { width: min(620px, 100%); padding: 22px; }
  .rtitle { font-size: 24px; font-weight: 700; margin-bottom: 8px; }
  .rrow { display: flex; gap: 16px; }
  .rrow img { width: min(200px, 34vw); aspect-ratio: 16 / 9; object-fit: cover; border-radius: var(--radius); flex: none; align-self: flex-start; }
  .rrow p { margin: 6px 0 0; font-size: 14.5px; line-height: 1.45; max-height: 9em; overflow-y: auto; }
  .recap .nbtns { flex-wrap: wrap; margin-top: 14px; }
  .look { margin: 14px 0 0; }
  .keys { display: grid; grid-template-columns: auto 1fr; gap: 12px 20px; margin: 0; padding: 4px 6px 10px; }
  .keys dt { font-weight: 700; }
  .keys dd { margin: 0; color: var(--dim); }
  @media (max-width: 599px) {
    .tools .btn { padding: 0 10px; }
    .mode, .vol input { display: none; }
    .rrow { flex-direction: column; }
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
    margin-left: 8px;
    white-space: nowrap;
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
  .ebtns { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px; }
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
  .afx { margin-bottom: 14px; overflow: hidden; }
  .find { color: var(--accent-text); }
  .langs { display: flex; gap: 8px; margin: 0 -4px 12px; padding: 0 4px 4px; }
  .langs .chip { flex: none; }
  .chip {
    flex: none;
    min-height: 38px;
    padding: 0 16px;
    border-radius: 999px;
    background: var(--panel);
    border: 1px solid var(--line);
    font-weight: 600;
    font-size: 14px;
    transition: background-color 0.2s, color 0.2s;
  }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }

  .sub .stext { display: flex; flex-direction: column; gap: 2px; min-width: 0; flex: 1; }
  .sync { display: flex; align-items: center; gap: 10px; min-height: 56px; padding: 10px 12px 10px 16px; }
  .sync .stext { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
  .sync .sl { font-size: 16px; font-weight: 500; }
  .sync .sh { font-size: 13px; line-height: 1.35; }
  .sync .btn { flex: none; }
  .sub .stitle { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .small { font-size: 13px; }
  .pad { padding: 8px 14px; margin: 0; }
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
  /* Scope matte: what fills the bars above and below a wide film. */
  .matte { position: absolute; inset: 0; pointer-events: none; z-index: 1; }
  .matte i { position: absolute; left: 0; right: 0; height: var(--bar); }
  .matte i:first-child { top: 0; }
  .matte i:last-child { bottom: 0; }
  .matte.curtain i {
    background:
      linear-gradient(to bottom, rgba(0, 0, 0, 0.55), transparent 35%, transparent 65%, rgba(0, 0, 0, 0.55)),
      repeating-linear-gradient(90deg, #3a0710 0, #6d0f1d 2.2%, #8a1626 3.4%, #5a0b17 5%, #2c050c 6.6%);
    box-shadow: inset 0 0 40px rgba(0, 0, 0, 0.8);
  }
  .matte.curtain i:first-child { -webkit-mask: linear-gradient(to bottom, #000 70%, rgba(0, 0, 0, 0.75)); mask: linear-gradient(to bottom, #000 70%, rgba(0, 0, 0, 0.75)); }
  .matte.curtain i:last-child { -webkit-mask: linear-gradient(to top, #000 70%, rgba(0, 0, 0, 0.75)); mask: linear-gradient(to top, #000 70%, rgba(0, 0, 0, 0.75)); }
  .matte.vignette i:first-child { background: radial-gradient(120% 140% at 50% 120%, rgba(255, 240, 220, 0.07), transparent 70%); }
  .matte.vignette i:last-child { background: radial-gradient(120% 140% at 50% -20%, rgba(255, 240, 220, 0.07), transparent 70%); }
  /* Film grain: a fine, moving grain like a print, from a tiny noise tile stepped every frame. */
  .grain {
    position: absolute;
    inset: -50%;
    pointer-events: none;
    z-index: 1;
    background-image: url("data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='160' height='160'><filter id='n'><feTurbulence type='fractalNoise' baseFrequency='0.9' numOctaves='2' stitchTiles='stitch'/><feColorMatrix values='0 0 0 0 0.5  0 0 0 0 0.5  0 0 0 0 0.5  0 0 0 1.6 -0.3'/></filter><rect width='100%' height='100%' filter='url(%23n)'/></svg>");
    mix-blend-mode: overlay;
    animation: grain 0.42s steps(10) infinite;
  }
  .grain.subtle { opacity: 0.22; }
  .grain.film { opacity: 0.42; }
  @keyframes grain {
    0% { transform: translate(0, 0); }
    10% { transform: translate(-5%, -7%); }
    20% { transform: translate(-12%, 4%); }
    30% { transform: translate(6%, -13%); }
    40% { transform: translate(-3%, 15%); }
    50% { transform: translate(-14%, 6%); }
    60% { transform: translate(9%, 2%); }
    70% { transform: translate(1%, 12%); }
    80% { transform: translate(3%, -18%); }
    90% { transform: translate(-9%, 8%); }
    100% { transform: translate(0, 0); }
  }
</style>
