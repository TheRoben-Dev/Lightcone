// The music player (desktop MusicPlayer): one <audio> element for the whole app, so music keeps
// playing while you browse and on the lock screen. A queue with shuffle and repeat, lock-screen
// controls through the Media Session API, and progress reports so Plex / Jellyfin count plays.
import { api, deviceCaps, type Item, type PlayResponse } from './api';
import { app } from './store.svelte';
import { sound } from './sound';
import type HlsType from 'hls.js';

export type Repeat = 'off' | 'all' | 'one';

class Music {
  queue = $state<Item[]>([]);
  index = $state(-1);
  playing = $state(false);
  loading = $state(false);
  position = $state(0);
  duration = $state(0);
  shuffle = $state(false);
  repeat = $state<Repeat>('off');
  /** The Now playing screen is open. */
  open = $state(false);

  private audio: HTMLAudioElement | null = null;
  private hls: HlsType | null = null;
  private res: PlayResponse | null = null;
  private offset = 0;
  private order: number[] = [];
  private reportTimer = 0;
  private ask = 0;

  get current(): Item | null {
    return this.queue[this.index] ?? null;
  }

  private el(): HTMLAudioElement {
    if (this.audio) return this.audio;
    const a = document.createElement('audio');
    a.preload = 'auto';
    a.setAttribute('playsinline', '');
    a.style.display = 'none';
    document.body.appendChild(a);
    a.addEventListener('play', () => { this.playing = true; this.syncSession(); });
    a.addEventListener('pause', () => { this.playing = false; this.report('paused'); this.syncSession(); });
    a.addEventListener('playing', () => (this.loading = false));
    a.addEventListener('waiting', () => (this.loading = true));
    a.addEventListener('timeupdate', () => {
      this.position = this.offset + a.currentTime;
      this.positionState();
    });
    a.addEventListener('ended', () => {
      if (this.res?.mode === 'remux' && this.position < this.duration - 3) return; // still being made
      this.report('stopped');
      if (this.repeat === 'one') void this.start(this.index);
      else void this.next(true);
    });
    a.addEventListener('error', () => {
      if (!this.current) return;
      app.notify(`Couldn’t play “${this.current.title}”.`, 'error');
      this.loading = false;
    });
    this.audio = a;
    this.mediaSession();
    return a;
  }

  /** Plays a list (an album, an artist's tracks) from one of its tracks. */
  async play(tracks: Item[], from = 0, shuffle = false, album?: Item | null) {
    const list = tracks
      .filter((t) => t.kind === 'track')
      .map((t) => ({ ...t, poster: t.poster ?? album?.poster ?? null, parentTitle: t.parentTitle ?? album?.title ?? null }));
    if (!list.length) return;
    this.queue = list;
    this.shuffle = shuffle;
    this.makeOrder(shuffle ? -1 : from);
    sound.play('launch');
    await this.start(shuffle ? this.order[0] : Math.max(0, list.findIndex((t) => t.id === tracks[from]?.id)));
  }

  /** A track on its own (from search or a shelf): its album around it, starting with it. */
  async playTrack(track: Item) {
    let tracks = [track];
    if (track.parentId) {
      try {
        const page = await api.item(track.parentId);
        if (page.children?.some((c) => c.id === track.id)) {
          await this.play(page.children, page.children.findIndex((c) => c.id === track.id), false, page.item);
          return;
        }
      } catch {
        // just the track
      }
    }
    await this.play(tracks, 0);
  }

  private makeOrder(first: number) {
    const n = this.queue.length;
    const idx = [...Array(n).keys()];
    if (this.shuffle) {
      for (let i = n - 1; i > 0; i--) {
        const j = Math.floor(Math.random() * (i + 1));
        [idx[i], idx[j]] = [idx[j], idx[i]];
      }
      if (first >= 0) {
        idx.splice(idx.indexOf(first), 1);
        idx.unshift(first);
      }
    }
    this.order = idx;
  }

  toggleShuffle() {
    this.shuffle = !this.shuffle;
    this.makeOrder(this.index);
    sound.play('toggle');
  }

  cycleRepeat() {
    this.repeat = this.repeat === 'off' ? 'all' : this.repeat === 'all' ? 'one' : 'off';
    sound.play('toggle');
  }

  private async start(index: number, at = 0) {
    const track = this.queue[index];
    if (!track) return;
    const ask = ++this.ask;
    const a = this.el();
    this.index = index;
    this.position = at;
    this.duration = track.duration ?? 0;
    this.loading = true;
    this.mediaSession();  // the film player may have taken the lock-screen controls
    this.syncSession();
    try {
      const r = await api.play(track.id, at, deviceCaps(), null);
      if (ask !== this.ask) return;
      this.res = r;
      this.duration = r.duration || this.duration;
      this.offset = r.mode === 'direct' ? 0 : r.offset;
      this.hls?.destroy();
      this.hls = null;
      const isHls = r.url.includes('.m3u8');
      if (isHls && !deviceCaps().hls) {
        const { default: Hls } = await import('hls.js');
        if (ask !== this.ask) return;
        this.hls = new Hls({ startPosition: 0 });
        this.hls.loadSource(r.url);
        this.hls.attachMedia(a);
      } else {
        a.src = r.url;
      }
      if (r.mode === 'direct' && at > 0) a.addEventListener('loadedmetadata', () => (a.currentTime = at), { once: true });
      await a.play();
      sound.duck = 1;
      clearInterval(this.reportTimer);
      this.reportTimer = window.setInterval(() => this.playing && this.report('playing'), 15000);
    } catch (e) {
      if (ask !== this.ask) return;
      this.loading = false;
      this.playing = false;
      // iOS blocks play() outside a tap: the track is ready, the play button starts it.
      if ((e as Error).name !== 'NotAllowedError') app.notify((e as Error).message, 'error');
    }
  }

  toggle() {
    const a = this.audio;
    if (!a || !this.current) return;
    if (a.paused) void a.play().catch(() => {});
    else a.pause();
  }

  pause() {
    this.audio?.pause();
  }

  async next(auto = false) {
    if (!this.queue.length) return;
    const pos = this.order.indexOf(this.index);
    let to = this.order[pos + 1];
    if (to === undefined) {
      if (this.repeat === 'all' || !auto) {
        if (this.shuffle) this.makeOrder(-1);
        to = this.order[0];
      } else {
        this.stopTimers();
        sound.duck = 0;
        this.syncSession();
        return;
      }
    }
    await this.start(to);
  }

  async prev() {
    if (this.position > 4) {
      await this.seek(0);
      return;
    }
    const pos = this.order.indexOf(this.index);
    await this.start(this.order[Math.max(0, pos - 1)]);
  }

  async jump(index: number) {
    await this.start(index);
  }

  /** Seeks in track time; past what a conversion has made so far, the stream restarts there. */
  async seek(t: number) {
    const a = this.audio;
    if (!a || !this.res) return;
    t = Math.max(0, Math.min(t, this.duration - 1));
    const local = t - this.offset;
    const end = a.seekable.length ? a.seekable.end(a.seekable.length - 1) : 0;
    if (this.res.mode === 'direct' || (local >= 0 && local <= end)) {
      a.currentTime = local;
      this.position = t;
    } else {
      await this.start(this.index, t);
    }
  }

  /** Closes the player: music stops and the bar goes away. */
  stop() {
    this.report('stopped');
    this.ask++;
    this.stopTimers();
    this.hls?.destroy();
    this.hls = null;
    if (this.audio) {
      this.audio.pause();
      this.audio.removeAttribute('src');
      this.audio.load();
    }
    if (this.res) void api.stop(this.res.session).catch(() => {});
    this.res = null;
    this.queue = [];
    this.index = -1;
    this.playing = false;
    this.open = false;
    sound.duck = 0;
    if ('mediaSession' in navigator) navigator.mediaSession.metadata = null;
  }

  private stopTimers() {
    clearInterval(this.reportTimer);
  }

  private report(state: 'playing' | 'paused' | 'stopped') {
    const t = this.current;
    if (!t || !this.duration) return;
    void api.progress(t.id, this.position, this.duration, state).catch(() => {});
  }

  private mediaSession() {
    if (!('mediaSession' in navigator)) return;
    const ms = navigator.mediaSession;
    ms.setActionHandler('play', () => void this.audio?.play());
    ms.setActionHandler('pause', () => this.audio?.pause());
    ms.setActionHandler('nexttrack', () => void this.next());
    ms.setActionHandler('previoustrack', () => void this.prev());
    try { ms.setActionHandler('seekto', (d) => d.seekTime != null && void this.seek(d.seekTime)); } catch { /* older iOS */ }
  }

  private syncSession() {
    if (!('mediaSession' in navigator)) return;
    const t = this.current;
    if (!t) return;
    const art = t.poster ? new URL(t.poster, location.href).href : '';
    navigator.mediaSession.metadata = new MediaMetadata({
      title: t.title,
      artist: t.subtitle ?? '',
      album: t.parentTitle ?? '',
      artwork: art ? [{ src: art, sizes: '600x600', type: 'image/jpeg' }] : [],
    });
    navigator.mediaSession.playbackState = this.playing ? 'playing' : 'paused';
  }

  private lastState = 0;
  private positionState() {
    if (!('mediaSession' in navigator) || !this.duration) return;
    const now = performance.now();
    if (now - this.lastState < 1000) return;
    this.lastState = now;
    try {
      navigator.mediaSession.setPositionState({ duration: this.duration, position: Math.min(this.position, this.duration), playbackRate: 1 });
    } catch { /* not supported */ }
  }
}

export const music = new Music();
