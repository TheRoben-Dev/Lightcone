// Google Cast screens. The server finds them and plays on them (GoogleCast.cs); this page only shows what
// they do and passes on what you tap, so it can be closed at any time and any other device can take over.
import { api, type CastPlayBody, type CastState } from './api';
import { app } from './store.svelte';

class GCast {
  plays = $state<CastState[]>([]);
  /** The screen whose remote is open. */
  open = $state<string | null>(null);
  /** The clock the position runs on between answers. */
  private now = $state(0);
  private at = 0;
  private timer = 0;
  private ask = 0;
  private users = 0;

  get current(): CastState | null {
    return this.plays.find((p) => p.state !== 'ended') ?? null;
  }
  get remote(): CastState | null {
    return this.plays.find((p) => p.key === this.open) ?? null;
  }
  position(p: CastState): number {
    const t = p.position + (p.state === 'playing' ? Math.max(0, this.now - this.at) / 1000 : 0);
    return p.duration ? Math.min(p.duration, t) : t;
  }

  /** Runs while the app is on screen: every 2 s with something playing, else now and then. */
  start(): () => void {
    this.users++;
    const tick = () => {
      this.now = performance.now();
      const wait = this.plays.length ? 2000 : 30000;
      if (document.visibilityState === 'visible' && this.now - this.ask > wait) void this.refresh();
    };
    const back = () => { if (document.visibilityState === 'visible') void this.refresh(); };
    document.addEventListener('visibilitychange', back);
    if (this.users === 1) this.timer = window.setInterval(tick, 500);
    void this.refresh();
    return () => {
      document.removeEventListener('visibilitychange', back);
      if (--this.users === 0) clearInterval(this.timer);
    };
  }

  async refresh() {
    this.ask = performance.now();
    const asked = this.ask;
    try {
      const plays = await api.gcast();
      if (asked === this.ask) this.take(plays);
    } catch {
      // Offline or signed out: the next round asks again.
    }
  }

  private take(plays: CastState[]) {
    for (const p of plays) {
      if (p.ending && (p.ending.ticket || p.ending.review)) app.review = { item: p.ending.item, ticket: p.ending.ticket ?? null, rate: p.ending.review, season: p.ending.season, whole: p.ending.whole };
      const was = this.plays.find((x) => x.key === p.key);
      if (p.error && was && was.error !== p.error) app.notify(p.error, 'error');
      if (p.state === 'ended' && this.open === p.key) this.open = null;
    }
    this.at = this.now = performance.now();
    this.plays = plays;
    if (this.open && !plays.some((p) => p.key === this.open)) this.open = null;
  }

  private put(p: CastState | null) {
    this.ask = performance.now(); // an answer still on its way is older than this one
    if (p) this.take([...this.plays.filter((x) => x.key !== p.key), p]);
  }

  async play(b: CastPlayBody) {
    this.put(await api.gcastPlay(b));
    this.open = b.target;
  }

  async control(key: string, command: string, value?: number) {
    try {
      this.put(await api.gcastControl(key, command, value));
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void this.refresh();
    }
  }
}

export const gcast = new GCast();
