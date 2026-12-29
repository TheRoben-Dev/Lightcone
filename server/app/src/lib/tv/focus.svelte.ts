// The TV focus engine: a remote's D-pad moves a focus ring to the nearest control in that direction,
// OK presses (hold OK for a tile's menu), Back closes the top sheet, leaves a page or steps out to the
// sidebar. The player gets TV rules: with its controls hidden, left / right seek and OK pauses; with
// them shown, the D-pad moves between its buttons. Text fields open Lightcone's own keyboard
// (TvKeyboard), never the TV's system keyboard. Ported from the web app's controller mode, so the
// ring, the sounds and the scrolling feel the same.
import { app } from '../store.svelte';
import { sound } from '../sound';
import { tv } from './shell.svelte';

const FOCUSABLE = 'button:not([disabled]), a[href], input:not([disabled]):not([type=hidden]), select, textarea, [tabindex]:not([tabindex="-1"])';
const ROOTS = ['home', 'movies', 'shows', 'music', 'clips', 'watchlist', 'memories', 'search'];
const LONG_PRESS = 550;

export type Dir = 'up' | 'down' | 'left' | 'right';

/** What the player hands the engine while it is open. */
export interface PlayerHooks {
  shown(): boolean;
  show(): void;
  hide(): void;
  toggle(): void;
  skip(dir: -1 | 1): void;
  stop(): void;
  close(): void;
  /** Long seeks (fast forward / rewind keys). */
  jump?(dir: -1 | 1): void;
}

class Focus {
  /** The input Lightcone's keyboard is typing into. */
  keyboard = $state<HTMLInputElement | HTMLTextAreaElement | null>(null);
  /** Set by TvKeyboard while it is open. */
  keys: { move(d: Dir): void; press(): void; del(): void; type(s: string): void; done(): void } | null = null;
  player: PlayerHooks | null = null;

  private focused: HTMLElement | null = null;
  private saved = new WeakMap<object, HTMLElement>();
  private lastScope: ParentNode | null = null;
  private lastMove = 0;
  private enterAt = 0;
  private enterLong = false;
  private lastTab = { i: 0, at: 0 };

  init() {
    window.addEventListener('keydown', (e) => this.onKey(e), { capture: true });
    window.addEventListener('keyup', (e) => this.onKeyUp(e), { capture: true });
    window.addEventListener('lc:back', () => this.input(() => this.back()));
    // A mouse or touch (TVs with pointer remotes) hides the ring until a key is used again.
    window.addEventListener('pointerdown', () => this.mark(null), { capture: true, passive: true });
    // Sheets portal themselves to the end of <body>: give them focus as they open, and hand it back after.
    new MutationObserver(() => this.settle()).observe(document.body, { childList: true });
    document.documentElement.classList.add('pad-on');
  }

  /** After a page change: put the ring on the page's first control once the page has drawn. */
  pageChanged() {
    this.mark(null);
    // Pages fade in and fetch their data: try again until something real has the ring.
    for (const t of [420, 900, 1600]) setTimeout(() => this.settle(true), t);
  }

  private settle(force = false) {
    const scope = this.scope();
    if (scope !== this.lastScope) {
      if (this.lastScope && this.focused?.isConnected) this.saved.set(this.lastScope, this.focused);
      this.lastScope = scope;
      const back = this.saved.get(scope);
      if (back && back.isConnected && this.visible(back)) return this.mark(back, false);
      return this.mark(this.inPlayer() ? null : this.first(), false);
    }
    if (force && !this.current() && !this.inPlayer()) this.mark(this.first(), false);
  }

  // ---------------- input ----------------

  private onKey(e: KeyboardEvent) {
    if (!tv.on) return;
    const k = e.key;
    const handled = (fn: () => void) => {
      e.preventDefault();
      e.stopPropagation();
      if (e.repeat && performance.now() - this.lastMove < 90) return;
      this.lastMove = performance.now();
      this.input(fn);
    };
    // Lightcone's keyboard takes everything while it is open.
    if (this.keyboard && this.keys) {
      const kb = this.keys;
      if (k.startsWith('Arrow')) return handled(() => kb.move(k.slice(5).toLowerCase() as Dir));
      if (k === 'Enter') return handled(() => kb.press());
      if (k === 'Backspace') return handled(() => kb.del());
      if (k === ' ' || k === 'MediaPlayPause') return handled(() => (k === ' ' ? kb.type(' ') : kb.done()));
      if (k === 'Escape' || k === 'GoBack' || k === 'BrowserBack') return handled(() => (this.keyboard = null));
      if (k.length === 1) return handled(() => kb.type(k));
      return;
    }
    switch (k) {
      case 'ArrowUp':
      case 'ArrowDown':
      case 'ArrowLeft':
      case 'ArrowRight':
        return handled(() => this.move(k.slice(5).toLowerCase() as Dir));
      case 'Enter':
        e.preventDefault();
        e.stopPropagation();
        if (!e.repeat) {
          this.enterAt = performance.now();
          this.enterLong = false;
        } else if (!this.enterLong && performance.now() - this.enterAt > LONG_PRESS) {
          this.enterLong = true;
          this.input(() => this.longPress());
        }
        return;
      case 'Escape':
      case 'GoBack':
      case 'BrowserBack':
        return handled(() => this.back());
      case 'MediaPlayPause':
      case 'MediaPlay':
      case 'MediaPause':
        if (this.player) return handled(() => { this.player!.toggle(); this.player!.show(); });
        return;
      case 'MediaStop':
        if (this.player) return handled(() => this.player!.close());
        return;
      case 'MediaFastForward':
      case 'MediaTrackNext':
        if (this.player) return handled(() => (this.player!.jump ?? this.player!.skip)(1));
        return;
      case 'MediaRewind':
      case 'MediaTrackPrevious':
        if (this.player) return handled(() => (this.player!.jump ?? this.player!.skip)(-1));
        return;
      case 'ContextMenu':
      case 'ColorF3Blue':
        return handled(() => this.longPress());
      case 'ChannelUp':
      case 'PageUp':
        if (!this.player) return handled(() => this.tab(-1));
        return;
      case 'ChannelDown':
      case 'PageDown':
        if (!this.player) return handled(() => this.tab(1));
        return;
      case ' ':
        if (this.player && !this.dialogOpen()) return handled(() => { this.player!.toggle(); this.player!.show(); });
        return;
    }
  }

  private onKeyUp(e: KeyboardEvent) {
    if (!tv.on || e.key !== 'Enter' || (this.keyboard && this.keys)) return;
    e.preventDefault();
    e.stopPropagation();
    const long = this.enterLong;
    this.enterLong = false;
    if (!long && this.enterAt) this.input(() => this.press());
    this.enterAt = 0;
  }

  /** Wakes ambient / screen-saver overlays first; that press does nothing else. */
  private input(fn: () => void) {
    if (document.querySelector('.amb')) {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Unidentified', cancelable: true }));
      return;
    }
    fn();
  }

  // ---------------- actions ----------------

  private move(d: Dir) {
    if (this.inPlayer() && this.player) {
      const p = this.player;
      if (!p.shown()) {
        if (d === 'left' || d === 'right') p.skip(d === 'left' ? -1 : 1);
        else {
          p.show();
          this.mark(this.playerMain());
        }
        return;
      }
      p.show();
      const cur = this.current();
      if (cur?.classList.contains('bar') && (d === 'left' || d === 'right')) {
        p.skip(d === 'left' ? -1 : 1);
        return;
      }
      if (!cur) return this.mark(this.playerMain());
    }
    const cur = this.current();
    if (cur instanceof HTMLInputElement && cur.type === 'range' && (d === 'left' || d === 'right')) {
      const step = Number(cur.step) || 1;
      cur.value = String(Number(cur.value) + (d === 'left' ? -step : step));
      cur.dispatchEvent(new Event('input', { bubbles: true }));
      cur.dispatchEvent(new Event('change', { bubbles: true }));
      sound.play('move');
      return;
    }
    const next = cur ? this.nearest(cur, d) : this.first();
    if (next) {
      this.mark(next);
      sound.play('move');
    }
  }

  private press() {
    if (this.inPlayer() && this.player) {
      const p = this.player;
      if (!p.shown()) {
        p.toggle();
        p.show();
        this.mark(this.playerMain());
        return;
      }
      p.show();
    }
    const el = this.current();
    if (!el) return this.mark(this.inPlayer() ? this.playerMain() : this.first());
    if ((el instanceof HTMLInputElement && /^(text|search|url|email|password|number|tel)?$/.test(el.type)) || el instanceof HTMLTextAreaElement) {
      this.keyboard = el;
      sound.play('confirm');
      return;
    }
    if (el instanceof HTMLInputElement && el.type === 'checkbox') {
      el.click();
      return;
    }
    el.click();
  }

  /** Hold OK (or the menu key): the focused tile's menu, like a long press on a phone. */
  private longPress() {
    const el = this.current();
    if (!el) return;
    // Tiles and episode rows open their menu on contextmenu (the long-press action listens for it).
    el.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
  }

  back() {
    sound.play('back');
    const dialogs = document.querySelectorAll('[role=dialog]');
    const top = dialogs[dialogs.length - 1] as HTMLElement | undefined;
    if (top) {
      const scrim = top.parentElement?.querySelector<HTMLElement>('.scrim');
      const close = top.querySelector<HTMLElement>('[aria-label=Close]');
      if (scrim) scrim.click();
      else if (close) close.click();
      else window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      return;
    }
    if (this.inPlayer() && this.player) {
      const p = this.player;
      if (p.shown()) {
        p.hide();
        this.mark(null);
      } else p.close();
      return;
    }
    if (app.switching) {
      app.switching = false;
      return;
    }
    if (ROOTS.includes(app.route.name) || app.route.name === 'settings' && !app.route.params.pane) {
      // Root pages: step out to the sidebar first, then Home, then leave the app.
      const nav = document.querySelector('nav');
      const inNav = !!(this.focused && nav?.contains(this.focused));
      if (nav && !inNav) {
        this.mark(nav.querySelector<HTMLElement>('.on') ?? nav.querySelector<HTMLElement>(FOCUSABLE));
        return;
      }
      if (app.route.name !== 'home') {
        app.navigate('/', true);
        return;
      }
      tv.exit();
      return;
    }
    app.back();
  }

  private tab(step: number) {
    const names = ['home', 'movies', 'shows', ...(app.settings?.musicTab ? ['music'] : []), ...(app.clips ? ['clips'] : []), 'watchlist', 'memories', 'search'];
    const paths = names.map((n) => (n === 'home' ? '/' : '/' + n));
    const at = performance.now() - this.lastTab.at < 900 ? this.lastTab.i : names.indexOf(app.route.name);
    const to = (at < 0 ? 0 : at + step + names.length) % names.length;
    this.lastTab = { i: to, at: performance.now() };
    sound.play('tab');
    app.navigate(paths[to], true);
  }

  // ---------------- finding things ----------------

  private dialogOpen() {
    return document.querySelectorAll('[role=dialog]').length > 0;
  }

  private scope(): ParentNode {
    const dialogs = document.querySelectorAll('[role=dialog]');
    if (dialogs.length) return dialogs[dialogs.length - 1];
    const player = document.querySelector('.player');
    return player ?? document;
  }

  private inPlayer() {
    return app.route.name === 'play' && !this.dialogOpen();
  }

  private playerMain(): HTMLElement | null {
    return document.querySelector<HTMLElement>('.player .upnext .btn.primary') ?? document.querySelector<HTMLElement>('.player .cbtn.main');
  }

  private current(): HTMLElement | null {
    const f = this.focused;
    if (f && f.isConnected && this.scope().contains(f) && this.visible(f)) return f;
    return null;
  }

  private visible(el: HTMLElement) {
    const r = el.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) return false;
    const cs = getComputedStyle(el);
    if (cs.visibility === 'hidden' || el.closest('[aria-hidden=true], [inert]')) return false;
    // The player's controls sit in a pointer-events: none layer while hidden; their buttons opt back in.
    return cs.pointerEvents !== 'none' || !!el.closest('.player');
  }

  private candidates(): HTMLElement[] {
    return [...this.scope().querySelectorAll<HTMLElement>(FOCUSABLE)].filter((el) => this.visible(el) && !el.closest('.touch'));
  }

  /** The first control in reading order on screen (the page's content before the sidebar). */
  private first(): HTMLElement | null {
    const all = this.candidates();
    const onScreen = all.filter((el) => {
      const r = el.getBoundingClientRect();
      return r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth;
    });
    const main = onScreen.filter((el) => !el.closest('nav'));
    return main.find((el) => el.matches('.btn.primary')) ?? main.find((el) => el.matches('.tile')) ?? main[0] ?? onScreen[0] ?? all[0] ?? null;
  }

  private nearest(from: HTMLElement, d: Dir): HTMLElement | null {
    const a = from.getBoundingClientRect();
    const ax = a.left + a.width / 2;
    const ay = a.top + a.height / 2;
    let best: HTMLElement | null = null;
    let score = Infinity;
    for (const el of this.candidates()) {
      if (el === from || el.contains(from) || from.contains(el)) continue;
      const r = el.getBoundingClientRect();
      let along: number;
      let across: number;
      if (d === 'left' || d === 'right') {
        along = d === 'right' ? r.left - a.right : a.left - r.right;
        across = Math.max(0, Math.max(r.top, a.top) - Math.min(r.bottom, a.bottom));
        if ((d === 'right' ? r.left + r.width / 2 - ax : ax - (r.left + r.width / 2)) <= 1) continue;
      } else {
        along = d === 'down' ? r.top - a.bottom : a.top - r.bottom;
        across = Math.max(0, Math.max(r.left, a.left) - Math.min(r.right, a.right));
        if ((d === 'down' ? r.top + r.height / 2 - ay : ay - (r.top + r.height / 2)) <= 1) continue;
      }
      const s = Math.max(0, along) + across * 2.5 + (across > 0 ? 40 : 0);
      if (s < score) {
        score = s;
        best = el;
      }
    }
    return best;
  }

  /** Moves the ring (null hides it). */
  mark(el: HTMLElement | null, reveal = true) {
    this.focused?.classList.remove('pad-focus', 'pad-round');
    this.focused = el;
    if (!el) return;
    el.classList.add('pad-focus');
    if (getComputedStyle(el).borderTopLeftRadius === '0px') el.classList.add('pad-round');
    // Text fields never take real focus: that would raise the TV's own keyboard.
    if (!(el instanceof HTMLInputElement && el.type !== 'range' && el.type !== 'checkbox') && !(el instanceof HTMLTextAreaElement)) el.focus({ preventScroll: true });
    if (reveal) this.reveal(el);
  }

  /** Scrolls the shelf it sits in sideways and the page (or sheet) up or down, only as far as needed. */
  private reveal(el: HTMLElement) {
    const behavior: ScrollBehavior = app.settings?.reduceMotion ? 'auto' : 'smooth';
    const r = el.getBoundingClientRect();
    const pad = 48;
    let x: HTMLElement | null = el.parentElement;
    let y: HTMLElement | null = null;
    for (let n = el.parentElement; n && n !== document.body; n = n.parentElement) {
      const cs = getComputedStyle(n);
      if (!y && /auto|scroll/.test(cs.overflowY) && n.scrollHeight > n.clientHeight) y = n;
      if (x && /auto|scroll/.test(cs.overflowX) && n.scrollWidth > n.clientWidth) {
        const b = n.getBoundingClientRect();
        const dx = r.left < b.left + pad ? r.left - b.left - pad : r.right > b.right - pad ? r.right - b.right + pad : 0;
        if (dx) n.scrollBy({ left: dx, behavior });
        x = null;
      }
    }
    if (el.closest('nav') || el.closest('.player')) return;
    const top = y ? y.getBoundingClientRect().top : 0;
    const bottom = y ? y.getBoundingClientRect().bottom : innerHeight;
    // Keep the focused row comfortably inside the screen, with the row above peeking in.
    const head = y ? pad : Math.min(160, innerHeight * 0.22);
    const dy = r.top < top + head ? r.top - top - head : r.bottom > bottom - pad ? r.bottom - bottom + pad : 0;
    if (!y && r.top + window.scrollY < innerHeight * 0.4) {
      window.scrollTo({ top: 0, behavior });
      return;
    }
    if (dy) (y ?? window).scrollBy({ top: dy, behavior });
  }
}

export const focus = new Focus();
