// App-wide state: route, layout size class, settings and theme, toasts.
import { setLanguage } from './i18n.svelte';
import { api, type Account, type AppSettings, type WebSettings } from './api';
import { applyTheme, findTheme, withSwatch, type Theme } from './themes';
import { sound } from './sound';

export type Route = { name: string; params: Record<string, string>; query: URLSearchParams };

function parse(): Route {
  const path = location.pathname;
  const query = new URLSearchParams(location.search);
  const seg = path.split('/').filter(Boolean);
  if (seg.length === 0) return { name: 'home', params: {}, query };
  if (seg[0] === 'item' && seg[1]) return { name: 'item', params: { id: decodeURIComponent(seg.slice(1).join('/')) }, query };
  if (seg[0] === 'play' && seg[1]) return { name: 'play', params: { id: decodeURIComponent(seg.slice(1).join('/')) }, query };
  if (seg[0] === 'cast' && seg[2]) return { name: 'cast', params: { source: decodeURIComponent(seg[1]), key: decodeURIComponent(seg[2]) }, query };
  if (seg[0] === 'clips' && seg[1]) return { name: 'clip', params: { id: decodeURIComponent(seg[1]) }, query };
  if (seg[0] === 'settings') return { name: 'settings', params: { pane: seg[1] ?? '' }, query };
  if ((seg[0] === 'browse' || seg[0] === 'person') && seg[1]) return { name: seg[0], params: { id: decodeURIComponent(seg[1]) }, query };
  return { name: seg[0], params: {}, query };
}

class AppState {
  route = $state<Route>(parse());
  width = $state(typeof window !== 'undefined' ? window.innerWidth : 1024);
  height = $state(typeof window !== 'undefined' ? window.innerHeight : 768);
  settings = $state<AppSettings | null>(null);
  web = $state<WebSettings | null>(null);
  theme = $state<Theme>(findTheme('lightcone'));
  toast = $state<{ text: string; kind: 'info' | 'error' | 'good'; id: number } | null>(null);
  version = $state('');
  /** Who's signed in on this device. */
  account = $state<Account | null>(null);
  /** Showing Who's watching? over the app (switching profiles). */
  switching = $state(false);
  /** Bumped when library state changes (watched, watchlist), so open pages refetch. */
  dirty = $state(0);
  /** Game clips are on for this server: their tab shows. */
  clips = $state(false);
  playing = $state(false);
  controller = $state(false);
  /** Picking collections for this item (the sheet is open while set). */
  collecting = $state<import('./api').Item | null>(null);
  /** Picking what to download of this item. */
  downloading = $state<import('./api').Item | null>(null);
  /** Asking which day this film, which Lightcone doesn't have, was seen. */
  seeing = $state<import('./api').Item | null>(null);
  /** One remembered film, opened from outside Memories. */
  memory = $state<import('./api').Ticket | null>(null);
  /** After a finished movie: its ticket stub and the Review card (shown once the player has closed). */
  review = $state<{ item: import('./api').Item; ticket: import('./api').Ticket | null; rate: boolean } | null>(null);

  /** Compact: phones in portrait. Medium: phones in landscape, small tablets. Regular: iPad and up. */
  get size(): 'compact' | 'medium' | 'regular' {
    if (this.width < 600) return 'compact';
    if (this.width < 900 || this.height < 500) return 'medium';
    return 'regular';
  }

  navigate(path: string, replace = false) {
    if (path === location.pathname + location.search) return;
    const go = () => {
      if (replace) history.replaceState({}, '', path);
      else history.pushState({ depth: (history.state?.depth ?? 0) + 1 }, '', path);
      this.route = parse();
      window.scrollTo({ top: 0 });
    };
    transition(go);
  }

  back(fallback = '/') {
    if ((history.state?.depth ?? 0) > 0) history.back();
    else this.navigate(fallback, true);
  }

  onPop() {
    transition(() => (this.route = parse()));
  }

  async loadSettings() {
    const s = await api.settings();
    this.settings = s.app;
    this.web = s.web;
    this.applyLook();
  }

  applyLook() {
    const s = this.settings;
    void setLanguage(s?.language);
    const base = findTheme(s?.theme);
    this.theme = withSwatch(base, s?.accents?.[base.id]);
    applyTheme(this.theme);
    document.documentElement.style.setProperty('--poster', String((s?.posterSize ?? 100) / 100));
    document.documentElement.classList.toggle('reduce-motion', !!s?.reduceMotion);
    sound.configure(this.theme.id, s?.soundVolume ?? 50, !!s?.projectorHum);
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

  notify(text: string, kind: 'info' | 'error' | 'good' = 'info') {
    const id = Date.now();
    this.toast = { text, kind, id };
    if (kind === 'error') sound.play('error');
    setTimeout(() => {
      if (this.toast?.id === id) this.toast = null;
    }, 3200);
  }
}

function transition(fn: () => void) {
  const d = document as Document & { startViewTransition?: (cb: () => void) => unknown };
  if (d.startViewTransition && !document.documentElement.classList.contains('reduce-motion')) d.startViewTransition(fn);
  else fn();
}

export const app = new AppState();

export function itemPath(id: string) {
  return '/item/' + encodeURIComponent(id);
}
