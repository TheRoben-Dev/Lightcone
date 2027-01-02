import { flushSync } from 'svelte';
// App-wide state: route, layout size class, settings and theme, toasts.
import { api, type Account, type AppSettings, type WebSettings } from './api';
import { applyTheme, findTheme, withSwatch, type Theme } from './themes';
import { sound } from './sound';

export type Route = { name: string; params: Record<string, string>; query: URLSearchParams };

/** Pages that are gone, and where their old addresses lead. */
const MOVED: Record<string, string> = { '/memories': '/scrapbook', '/tickets': '/scrapbook', '/music': '/' };
const moved = MOVED[location.pathname.replace(/\/$/, '')];
if (moved) history.replaceState(history.state, '', moved);

function parse(at = location.pathname + location.search): Route {
  const { pathname: path, searchParams: query } = new URL(at, location.origin);
  const seg = path.split('/').filter(Boolean);
  if (seg.length === 0) return { name: 'home', params: {}, query };
  if (seg[0] === 'item' && seg[1]) return { name: 'item', params: { id: decodeURIComponent(seg.slice(1).join('/')) }, query };
  if (seg[0] === 'play' && seg[1]) return { name: 'play', params: { id: decodeURIComponent(seg.slice(1).join('/')) }, query };
  if (seg[0] === 'cast' && seg[2]) return { name: 'cast', params: { source: decodeURIComponent(seg[1]), key: decodeURIComponent(seg[2]) }, query };
  if (seg[0] === 'clips' && seg[1]) return { name: 'clip', params: { id: decodeURIComponent(seg[1]) }, query };
  if (seg[0] === 'social' && seg[1] === 'shot' && seg[2]) return { name: 'clip', params: { id: decodeURIComponent(seg[2]), shot: '1' }, query };
  if (seg[0] === 'social') return { name: 'social', params: { section: seg[1] ?? '', id: decodeURIComponent(seg[2] ?? '') }, query };
  if (seg[0] === 'u' && seg[1]) return { name: 'u', params: { name: decodeURIComponent(seg[1]) }, query };
  if (seg[0] === 'swipe') return { name: 'swipe', params: { id: decodeURIComponent(seg[1] ?? '') }, query };
  if (seg[0] === 'party') return { name: 'party', params: { id: decodeURIComponent(seg[1] ?? '') }, query };
  if (seg[0] === 'messages') return { name: 'messages', params: { id: decodeURIComponent(seg[1] ?? '') }, query };
  if (seg[0] === 'settings') return { name: 'settings', params: { pane: seg[1] ?? '' }, query };
  if ((seg[0] === 'browse' || seg[0] === 'person') && seg[1]) return { name: seg[0], params: { id: decodeURIComponent(seg[1]) }, query };
  if (seg[0] === 'requests') return { name: 'ballot', params: {}, query }; // what it was called before
  if (seg[0] === 'anime') return { name: 'anime', params: { section: seg[1] ?? '', pick: decodeURIComponent(seg.slice(2).join('/')) }, query };
  return { name: seg[0], params: {}, query };
}

/** Each page's note in the browser's history. A title's says which page it lies over, and how deep that one is. */
type Mark = { depth: number; under?: string; at?: number } | null;
const mark = () => history.state as Mark;
const over = (r: Route) => r.name === 'item' || r.name === 'play';

class AppState {
  route = $state<Route>(parse());
  private pageUrl = '';
  /** The page a title lies over. For every other address: the page itself. */
  private page = $state<Route>(this.below(this.route));
  /** TVs show a title as a page of its own: a remote steers better there. */
  full = $state(false);
  /** The page in the window, behind a title's pop-up if there is one. */
  get here(): Route { return this.full ? this.route : this.page; }
  /** A title is open over the page. */
  get titled(): boolean { return !this.full && this.route.name === 'item'; }
  /** How many steps the open title is from the page under it: more than one, and there is a Back. */
  titleDepth = $state(1);
  /** How far the open title is scrolled. Set by its window. */
  titleY: (() => number) | null = null;
  returningTitle = 0;
  width = $state(typeof window !== 'undefined' ? window.innerWidth : 1024);
  height = $state(typeof window !== 'undefined' ? window.innerHeight : 768);
  settings = $state<AppSettings | null>(null);
  web = $state<WebSettings | null>(null);
  theme = $state<Theme>(findTheme('lightcone'));
  toast = $state<{ text: string; kind: 'info' | 'error' | 'good'; id: number; undo?: () => void } | null>(null);
  version = $state('');
  /** Who's signed in on this device. */
  account = $state<Account | null>(null);
  /** Bumped when library state changes (watched, watchlist), so open pages refetch. */
  dirty = $state(0);
  /** Game clips are on for this server: their tab shows. */
  clips = $state(false);
  playing = $state(false);
  /** What's typed in the search field: the one in the side menu, or the Search page's own. */
  search = $state('');
  /** The notifications pop-up is open. */
  notices = $state(false);
  /** The menu on your own name is open. */
  mine = $state(false);
  /** The messages pop-up: null while it is closed, '' for the list, or the id of who you're writing with. */
  chat = $state<string | null>(null);
  controller = $state(false);
  /** The title whose cover was tapped last: its window opens with it. */
  tapped: import('./api').Item | null = null;
  /** Picking collections for this item (the sheet is open while set). */
  collecting = $state<import('./api').Item | null>(null);
  /** A title on its way to a friend. */
  sending = $state<import('./api').Item | null>(null);
  /** A title to watch together: picking who to ask (`to`: picked already). */
  partying = $state<{ item: import('./api').Item; to?: string[]; /** Everyone in this group in Messages. */ group?: { id: string; name: string } } | null>(null);
  /** Asking which day this film, which Lightcone doesn't have, was seen. */
  seeing = $state<import('./api').Item | null>(null);
  /** One remembered film, opened from outside the Scrapbook. */
  memory = $state<import('./api').Ticket | null>(null);
  /** How was it? After a finished movie or show (once the player has closed), or asked for. `again`: changing what was said before. */
  review = $state<{ item: import('./api').Item; ticket: import('./api').Ticket | null; rate: boolean; again?: boolean; /** One season of the show, or with `whole` the show that ended with it. */ season?: import('./api').SeasonOf | null; whole?: boolean } | null>(null);

  /** Compact: phones in portrait. Medium: phones in landscape, small tablets. Regular: iPad and up. */
  get size(): 'compact' | 'medium' | 'regular' {
    if (this.width < 600) return 'compact';
    if (this.width < 900 || this.height < 500) return 'medium';
    return 'regular';
  }

  /** Where each page of this visit was scrolled to, by its depth in the history. */
  private scrolls = new Map<number, number>();
  private titleScrolls = new Map<number, number>();
  private depth = mark()?.depth ?? 0;

  /** The page this address shows, or for a title or the player the one it was opened from. */
  private below(r: Route): Route {
    const url = over(r) ? (mark()?.under ?? (this.pageUrl || '/')) : location.pathname + location.search;
    if (url === this.pageUrl) return this.page;
    this.pageUrl = url;
    return parse(url);
  }
  private leave() {
    this.scrolls.set(this.depth, window.scrollY);
    if (this.titled) this.titleScrolls.set(this.depth, this.titleY?.() ?? 0);
  }

  navigate(path: string, replace = false) {
    if (path === location.pathname + location.search) return;
    this.wentBack = false;
    this.leave();
    // Pages may have noted a choice in their own address (Browse, Search).
    if (!over(this.route)) this.pageUrl = location.pathname + location.search;
    const next = parse(path);
    // Back to where the page under a title was, when the player comes in between.
    const y = over(next) ? (this.scrolls.get(over(this.route) ? (mark()?.at ?? -1) : this.depth) ?? 0) : 0;
    this.returningTitle = 0;
    if (replace) history.replaceState(history.state, '', path);
    else {
      const m = mark();
      const from = over(this.route) ? { under: m?.under, at: m?.at } : { under: location.pathname + location.search, at: this.depth };
      this.titleScrolls.delete(this.depth + 1);
      history.pushState({ depth: ++this.depth, ...(over(next) ? from : {}) }, '', path);
    }
    this.show(y);
  }

  /** Closes the open title, however many were opened from one another. */
  closeTitle() {
    const m = mark();
    if (!this.titled) return;
    if (m?.under && m.at !== undefined && m.depth > m.at) history.go(m.at - m.depth);
    else this.navigate(this.pageUrl || '/', true);
  }

  back(fallback = '/') {
    if ((history.state?.depth ?? 0) > 0) history.back();
    else this.navigate(fallback, true);
  }

  /** The last move was back to an earlier page. */
  wentBack = false;

  onPop() {
    this.leave();
    this.wentBack = (mark()?.depth ?? 0) < this.depth;
    this.depth = mark()?.depth ?? 0;
    this.returningTitle = this.titleScrolls.get(this.depth) ?? 0;
    this.show(this.scrolls.get(this.depth) ?? 0);
  }

  /** The scroll position the page being opened goes back to (0: the top), so lists draw far enough down. */
  returning = 0;

  /** Loads the page being opened in the server's newer version of the app, if there is one (renew.ts). */
  renew: ((y: number) => boolean) | null = null;

  /** Before the page loads again: where it was scrolled to, and the pages behind it. */
  private kept = false;
  keepPlace(y: number) {
    if (this.kept) return;
    this.kept = true;
    try {
      sessionStorage.setItem('lc.place', JSON.stringify({ url: location.href, y, scrolls: [...this.scrolls], title: this.titleY?.() ?? 0, titles: [...this.titleScrolls] }));
    } catch {
      /* private mode: it opens at the top */
    }
  }
  takePlace() {
    try {
      const p = JSON.parse(sessionStorage.getItem('lc.place') ?? 'null');
      sessionStorage.removeItem('lc.place');
      if (p?.url !== location.href) return;
      this.scrolls = new Map(p.scrolls);
      this.titleScrolls = new Map(p.titles);
      this.returning = p.y;
      if (p.y > 0) returnTo(p.y);
    } catch {
      /* it opens at the top */
    }
  }

  /** Swaps the page in one step: no transition, so the menu never moves and taps answer at once. */
  private show(y: number) {
    const next = parse(), was = this.page, page = this.below(next);
    const m = mark();
    // Only a title opens, changes or closes: the page behind it stays exactly as it is.
    const same = !this.full && page === was && this.route.name !== 'play' && next.name !== 'play';
    if (!same && this.renew?.(y)) return;
    const swap = () => {
      this.route = next;
      this.page = page;
      if (next.name === 'item') this.titleDepth = m?.at === undefined ? 1 : m.depth - m.at;
    };
    if (same) return flushSync(swap);
    stopReturning();
    this.returning = y;
    flushSync(swap);
    window.scrollTo(0, y);
    if (y > 0 && Math.abs(window.scrollY - y) > 2) returnTo(y);
  }

  async loadSettings() {
    const s = await api.settings();
    this.settings = s.app;
    this.web = s.web;
    this.applyLook();
  }

  applyLook() {
    const s = this.settings;
    const base = findTheme(s?.theme);
    this.theme = withSwatch(base, s?.accents?.[base.id]);
    applyTheme(this.theme);
    document.documentElement.style.setProperty('--poster', String((s?.posterSize ?? 100) / 100));
    document.documentElement.classList.toggle('reduce-motion', !!s?.reduceMotion);
    sound.configure(s?.soundVolume ?? 50, !!s?.projectorHum);
  }

  async save(patch: Partial<AppSettings>) {
    if (!this.settings) return;
    this.settings = { ...this.settings, ...patch };
    this.applyLook();
    try {
      const s = await api.saveSettings(this.settings);
      this.settings = s.app;
    } catch (e) {
      this.notify((e as Error).message, 'error');
    }
  }

  async saveWeb(patch: Partial<WebSettings>) {
    if (!this.web) return;
    this.web = { ...this.web, ...patch };
    await api.saveSettings(undefined, this.web);
  }

  get isAdmin() {
    return this.account?.role === 'owner' || this.account?.role === 'admin';
  }

  notify(text: string, kind: 'info' | 'error' | 'good' = 'info', undo?: () => void) {
    const id = Date.now();
    this.toast = { text, kind, id, undo };
    setTimeout(() => {
      if (this.toast?.id === id) this.toast = null;
    }, undo ? 7000 : 3200);
  }
}

let stopReturning = () => {};
/** A page still loading is too short to scroll: keep trying as it grows, until it's there or the person scrolls. */
function returnTo(y: number) {
  const grow = new ResizeObserver(() => {
    window.scrollTo(0, y);
    if (Math.abs(window.scrollY - y) <= 2) stop();
  });
  const timer = setTimeout(() => stop(), 4000);
  const mine = ['wheel', 'touchstart', 'pointerdown', 'keydown'];
  const stop = () => {
    grow.disconnect();
    clearTimeout(timer);
    for (const e of mine) window.removeEventListener(e, stop, true);
    stopReturning = () => {};
  };
  for (const e of mine) window.addEventListener(e, stop, true);
  stopReturning = stop;
  grow.observe(document.body);
}

export const app = new AppState();

export function itemPath(id: string) {
  return '/item/' + encodeURIComponent(id);
}
