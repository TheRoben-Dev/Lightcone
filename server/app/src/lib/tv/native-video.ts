// A stand-in for <video> backed by a TV shell's native player (Media3 / ExoPlayer on Android TV).
// It implements just what the player page uses (src, currentTime, paused, play / pause, buffered,
// seekable, the usual media events), so Player.svelte drives it like a video element. The picture is
// drawn natively under the page, which turns transparent while it plays; Lightcone's controls,
// grain, scope matte and cards stay on top.
import { tv, unwrap, type NativePlayer, type NativeState } from './shell.svelte';

class Ranges {
  constructor(private ends: number[]) {}
  get length() {
    return this.ends.length;
  }
  start() {
    return 0;
  }
  end(i: number) {
    return this.ends[i] ?? 0;
  }
}

export class NativeVideo extends EventTarget {
  private p: NativePlayer;
  private s: NativeState = { position: 0, duration: 0, buffered: 0, paused: true, state: 'idle', width: 0, height: 0 };
  private url = '';
  private start = 0;
  private wantPlay = false;
  private opened = false;
  private listener = (e: Event) => this.onNative((e as CustomEvent).detail);
  /** Extra options for the next open (sideloaded subtitles, track picks). */
  next: Parameters<NativePlayer['open']>[2] = {};
  readyState = 0;

  constructor() {
    super();
    this.p = tv.shell!.player!;
    window.addEventListener('lc:native', this.listener);
  }

  dispose() {
    window.removeEventListener('lc:native', this.listener);
    this.p.stop();
  }

  get src() {
    return this.url;
  }
  set src(url: string) {
    this.url = url;
    this.opened = false;
    this.readyState = 0;
    this.s = { ...this.s, position: 0, buffered: 0, duration: 0, state: 'idle' };
    // Opened on play() (or right away when autoplay follows), so a seek before the first frame lands
    // as the start position instead of a second request.
    queueMicrotask(() => this.openNow());
  }

  private openNow() {
    if (this.opened || !this.url) return;
    this.opened = true;
    const abs = new URL(this.url, location.href).href;
    const sub = this.next?.subtitleUrl ? new URL(this.next.subtitleUrl, location.href).href : null;
    this.p.open(abs, this.start, { ...this.next, subtitleUrl: sub });
    this.start = 0;
    if (this.wantPlay) this.p.play();
    else this.p.pause();
  }

  get currentTime() {
    return this.s.position;
  }
  set currentTime(t: number) {
    if (!this.opened) {
      this.start = t;
      return;
    }
    this.s.position = t;
    this.p.seek(t);
  }
  get duration() {
    return this.s.duration || NaN;
  }
  get paused() {
    return this.s.paused;
  }
  get ended() {
    return this.s.state === 'ended';
  }
  get videoWidth() {
    return this.s.width;
  }
  get videoHeight() {
    return this.s.height;
  }
  get buffered() {
    return new Ranges(this.s.buffered > 0 ? [this.s.buffered] : []);
  }
  get seekable() {
    return new Ranges(this.s.duration > 0 ? [this.s.duration] : []);
  }

  play(): Promise<void> {
    this.wantPlay = true;
    if (this.opened) this.p.play();
    return Promise.resolve();
  }
  pause() {
    this.wantPlay = false;
    if (this.opened) this.p.pause();
  }
  load() {}
  removeAttribute(name: string) {
    if (name === 'src') {
      this.url = '';
      this.opened = false;
      this.p.stop();
    }
  }
  setFill(fill: boolean) {
    this.p.setFill?.(fill);
  }
  selectAudio(order: number) {
    this.p.selectAudio?.(order);
  }
  selectText(order: number) {
    this.p.selectText?.(order);
  }

  private fire(type: string) {
    this.dispatchEvent(new Event(type));
  }

  private onNative(d: (NativeState & { type: string }) | string) {
    const n = unwrap<NativeState & { type: string }>(d);
    if (!n) return;
    const was = this.s;
    this.s = { ...was, ...n };
    switch (n.type) {
      case 'ready':
        if (this.readyState < 2) {
          this.readyState = 4;
          this.fire('loadedmetadata');
          this.fire('canplay');
        }
        break;
      case 'buffering':
        this.fire('waiting');
        break;
      case 'playing':
        this.fire('playing');
        break;
      case 'play':
        this.fire('play');
        break;
      case 'pause':
        this.fire('pause');
        break;
      case 'size':
        this.fire('resize');
        break;
      case 'ended':
        this.fire('ended');
        break;
      case 'error':
        this.dispatchEvent(new CustomEvent('error', { detail: n.error }));
        break;
    }
    if (n.type === 'time' || n.type === 'playing' || n.type === 'ready') this.fire('timeupdate');
  }
}
