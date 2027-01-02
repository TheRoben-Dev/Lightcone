// The toast for an award someone just gave you. One at a time: several that wait become one line that opens
// the notifications, and nothing shows over a film. What was missed while away is told once, the same way.
import { app } from './store.svelte';
import { live } from './live';
import { notices, type Notice } from './notices.svelte';

/** One award, and the notification it is part of. */
export interface Gift { kind: string; at: string; by: string; on: Notice }

const STAY = 9000;

class AwardNews {
  shown = $state.raw<{ id: string; list: Gift[] } | null>(null);
  private timer = 0;
  private left = 0;
  private since = 0;

  /** Up to when this device has told about them: a reload, or a second window, doesn't say it again. */
  private get key() { return `award-news:${app.account?.id}`; }
  private told() { try { return Number(localStorage.getItem(this.key)) || 0; } catch { return 0; } }
  private tell(l: Gift[]) {
    try { localStorage.setItem(this.key, String(Math.max(this.told(), ...l.map((n) => Date.parse(n.at))))); } catch { /* it may be told twice */ }
  }

  /** Shows what is new, unless it has to wait: a film is on, or the window is out of sight. */
  next = () => {
    if (this.shown || !app.account || app.playing || document.hidden || document.fullscreenElement) return;
    const told = this.told();
    const list = (notices.got?.items ?? []).filter((n) => n.kind === 'award' && !n.seen)
      .flatMap((on) => (on.gifts ?? []).map((g) => ({ ...g, on }))).filter((g) => Date.parse(g.at) > told).sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
    if (!list.length) return;
    this.tell(list);
    // They are looking at the list it is in.
    if (app.notices) return;
    this.shown = { id: list[0].at, list };
    this.left = STAY;
    this.go();
  };
  /** It waits while someone points at it. */
  hold = () => {
    clearTimeout(this.timer);
    this.left = Math.max(1500, this.left - (Date.now() - this.since));
  };
  go = () => {
    clearTimeout(this.timer);
    this.since = Date.now();
    this.timer = window.setTimeout(this.close, this.left);
  };
  close = () => {
    clearTimeout(this.timer);
    this.shown = null;
    setTimeout(this.next, 600);
  };
  open = () => {
    const l = this.shown?.list;
    this.close();
    // All on one thing: that is where to look.
    if (l?.every((g) => g.on.id === l[0].on.id)) app.navigate(l[0].on.url);
    else if (l) app.notices = true;
  };
  /** Listens for someone who is signed in. Stops with what it returns. */
  listen() {
    const look = () => void notices.refresh().then(this.next);
    const offs = [live.on('award', look), live.onUp(look)];
    document.addEventListener('visibilitychange', this.next);
    document.addEventListener('fullscreenchange', this.next);
    return () => {
      for (const f of offs) f();
      document.removeEventListener('visibilitychange', this.next);
      document.removeEventListener('fullscreenchange', this.next);
      clearTimeout(this.timer);
      this.shown = null;
    };
  }
}
export const awardNews = new AwardNews();
