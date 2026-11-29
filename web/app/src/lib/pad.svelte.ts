// Controller mode (desktop Controller mode, optional here): a game controller drives the same
// screens through focus. D-pad / left stick move focus to the nearest control in that direction,
// A presses, B goes back (or closes a sheet), X opens a tile's menu, LB / RB switch tabs, View opens Settings and Start
// plays / pauses. Text fields open Lightcone's own keyboard (PadKeyboard, same layout as desktop):
// X deletes, Y adds a space, Start is Done. Off by default; a per-device choice, because the
// controller belongs to the device.
import { app } from './store.svelte';
import { music } from './music.svelte';
import { sound } from './sound';

const KEY = 'lc.controller';
// Standard mapping button indices.
const A = 0, B = 1, X = 2, Y = 3, LB = 4, RB = 5, VIEW = 8, START = 9, UP = 12, DOWN = 13, LEFT = 14, RIGHT = 15;
const FOCUSABLE = 'button:not([disabled]), a[href], input:not([disabled]):not([type=hidden]), select, textarea, [tabindex]:not([tabindex="-1"])';

type Dir = 'up' | 'down' | 'left' | 'right';

class Pad {
  enabled = $state(false);
  /** A controller has been seen since the page loaded. */
  connected = $state(false);
  /** The input the on-screen keyboard is typing into. */
  keyboard = $state<HTMLInputElement | HTMLTextAreaElement | null>(null);
  /** Set by PadKeyboard: it takes moves and presses while open. */
  keys: { move(d: Dir): void; press(): void; del(): void; space(): void; done(): void } | null = null;

  private raf = 0;
  private prev: boolean[] = [];
  private held: { d: Dir; next: number } | null = null;
  private focused: HTMLElement | null = null;
  private lastTab = { i: 0, at: 0 };

  init() {
    try {
      this.enabled = localStorage.getItem(KEY) === '1';
      document.documentElement.classList.toggle('pad-on', this.enabled);
    } catch {
      /* private mode */
    }
    window.addEventListener('gamepadconnected', () => {
      this.connected = true;
      this.loop();
    });
    window.addEventListener('gamepaddisconnected', () => {
      this.connected = this.pads().length > 0;
    });
    // Touch or a mouse hides the focus ring until the controller is used again.
    window.addEventListener('pointerdown', () => this.mark(null), { capture: true, passive: true });
    if (this.pads().length) {
      this.connected = true;
      this.loop();
    }
  }

  set(on: boolean) {
    this.enabled = on;
    document.documentElement.classList.toggle('pad-on', on);
    try {
      localStorage.setItem(KEY, on ? '1' : '0');
    } catch {
      /* private mode */
    }
    if (!on) {
      this.mark(null);
      this.keyboard = null;
    } else this.loop();
  }

  private pads(): Gamepad[] {
    try {
      return (navigator.getGamepads?.() ?? []).filter((p): p is Gamepad => !!p && p.connected);
    } catch {
      return []; // not allowed (insecure context)
    }
  }

  private loop() {
    if (this.raf) return;
    const tick = () => {
      this.raf = 0;
      const pads = this.pads();
      if (!this.enabled || !pads.length) {
        this.prev = [];
        this.held = null;
        return;
      }
      this.read(pads[0]);
      this.raf = requestAnimationFrame(tick);
    };
    this.raf = requestAnimationFrame(tick);
  }

  private read(p: Gamepad) {
    const b = p.buttons.map((x) => x.pressed || x.value > 0.5);
    const ax = p.axes[0] ?? 0;
    const ay = p.axes[1] ?? 0;
    const dir: Dir | null = b[UP] || ay < -0.55 ? 'up' : b[DOWN] || ay > 0.55 ? 'down' : b[LEFT] || ax < -0.55 ? 'left' : b[RIGHT] || ax > 0.55 ? 'right' : null;
    const now = performance.now();
    if (dir) {
      if (!this.held || this.held.d !== dir) {
        this.held = { d: dir, next: now + 380 };
        this.input(() => this.move(dir));
      } else if (now >= this.held.next) {
        this.held.next = now + 110;
        this.input(() => this.move(dir));
      }
    } else this.held = null;
    const down = (i: number) => b[i] && !this.prev[i];
    for (const i of [A, B, X, Y, LB, RB, VIEW, START]) if (down(i)) this.input(() => this.button(i));
    this.prev = b;
  }

  /** Wakes ambient mode first; that press does nothing else (like a tap). */
  private input(fn: () => void) {
    if (document.querySelector('.amb')) {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Unidentified', cancelable: true }));
      return;
    }
    fn();
  }

  private key(key: string) {
    window.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
  }

  private scope(): ParentNode {
    const dialogs = document.querySelectorAll('[role=dialog]');
    return dialogs.length ? dialogs[dialogs.length - 1] : document;
  }

  private inPlayer() {
    return app.route.name === 'play' && this.scope() === document;
  }

  private move(d: Dir) {
    if (this.keyboard && this.keys) return this.keys.move(d);
    if (this.inPlayer()) {
      // Left / right seek, up / down show the controls (like the desktop player).
      if (d === 'left' || d === 'right') this.key(d === 'left' ? 'ArrowLeft' : 'ArrowRight');
      else this.key('Shift');
      return;
    }
    const cur = this.current();
    if (cur instanceof HTMLInputElement && cur.type === 'range' && (d === 'left' || d === 'right')) {
      const step = Number(cur.step) || 1;
      cur.value = String(Number(cur.value) + (d === 'left' ? -step : step));
      cur.dispatchEvent(new Event('input', { bubbles: true }));
      cur.dispatchEvent(new Event('change', { bubbles: true }));
      return;
    }
    const next = cur ? this.nearest(cur, d) : this.first();
    if (next) {
      this.mark(next);
      sound.play('move');
    }
  }

  private button(i: number) {
    if (this.keyboard && this.keys) {
      if (i === A) this.keys.press();
      else if (i === X) this.keys.del();
      else if (i === Y) this.keys.space();
      else if (i === START) this.keys.done();
      else if (i === B) this.keyboard = null;
      return;
    }
    if (this.inPlayer()) {
      if (i === A || i === START) this.key(' ');
      else if (i === B) this.key('Escape');
      return;
    }
    switch (i) {
      case A: {
        const el = this.current();
        if (!el) return this.mark(this.first());
        if ((el instanceof HTMLInputElement && /^(text|search|url|email|password|number|tel)?$/.test(el.type)) || el instanceof HTMLTextAreaElement) {
          this.keyboard = el;
        } else el.click();
        break;
      }
      case B: {
        const dialogs = document.querySelectorAll('[role=dialog]');
        const top = dialogs[dialogs.length - 1];
        if (top) {
          const scrim = top.parentElement?.querySelector<HTMLElement>('.scrim');
          (scrim ?? top.querySelector<HTMLElement>('[aria-label=Close]'))?.click();
          if (!scrim) this.key('Escape');
        } else if (!['home', 'movies', 'shows', 'music', 'watchlist', 'search'].includes(app.route.name)) app.back();
        this.mark(null);
        break;
      }
      case LB:
      case RB:
        this.tab(i === LB ? -1 : 1);
        break;
      case VIEW:
        sound.play('confirm');
        app.navigate('/settings');
        this.mark(null);
        break;
      case X:
        // More for the focused tile (its long-press menu).
        this.current()?.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }));
        break;
      case START:
        if (music.current) music.toggle();
        break;
    }
  }

  private tab(step: number) {
    const tabs = ['/', '/movies', '/shows', ...(app.settings?.musicTab ? ['/music'] : []), '/watchlist', '/search'];
    const names = ['home', 'movies', 'shows', ...(app.settings?.musicTab ? ['music'] : []), 'watchlist', 'search'];
    // Quick presses run ahead of the page change, so remember where the last one went.
    const at = performance.now() - this.lastTab.at < 900 ? this.lastTab.i : names.indexOf(app.route.name);
    const to = (at < 0 ? 0 : at + step + tabs.length) % tabs.length;
    this.lastTab = { i: to, at: performance.now() };
    sound.play('tab');
    app.navigate(tabs[to], true);
    this.mark(null);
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
    return cs.visibility !== 'hidden' && cs.pointerEvents !== 'none' && !el.closest('[aria-hidden=true], [inert]');
  }

  private candidates(): HTMLElement[] {
    return [...this.scope().querySelectorAll<HTMLElement>(FOCUSABLE)].filter((el) => this.visible(el));
  }

  /** The first control in reading order that is on screen (the page's content before the nav). */
  private first(): HTMLElement | null {
    const all = this.candidates();
    const onScreen = all.filter((el) => {
      const r = el.getBoundingClientRect();
      return r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth;
    });
    const main = onScreen.filter((el) => !el.closest('nav'));
    return main[0] ?? onScreen[0] ?? all[0] ?? null;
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
      // Distance along the direction (edge to edge) and across it (overlap counts as zero).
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
  mark(el: HTMLElement | null) {
    this.focused?.classList.remove('pad-focus', 'pad-round');
    this.focused = el;
    if (!el) return;
    el.classList.add('pad-focus');
    if (getComputedStyle(el).borderTopLeftRadius === '0px') el.classList.add('pad-round');
    if (!(el instanceof HTMLInputElement && el.type !== 'range') && !(el instanceof HTMLTextAreaElement)) el.focus({ preventScroll: true });
    this.reveal(el);
  }

  /** Scrolls the shelf it sits in sideways and the page (or sheet) up or down, only as far as needed. */
  private reveal(el: HTMLElement) {
    const behavior: ScrollBehavior = app.settings?.reduceMotion ? 'auto' : 'smooth';
    const r = el.getBoundingClientRect();
    const pad = 28;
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
    const top = y ? y.getBoundingClientRect().top : 0;
    const bottom = y ? y.getBoundingClientRect().bottom : innerHeight - (parseFloat(getComputedStyle(document.querySelector('.shell') ?? document.documentElement).getPropertyValue('--tabbar')) || 0) - (document.querySelector('.mini') ? 80 : 0);
    const head = y ? pad : 90;
    const dy = r.top < top + head ? r.top - top - head : r.bottom > bottom - pad ? r.bottom - bottom + pad : 0;
    if (dy) (y ?? window).scrollBy({ top: dy, behavior });
  }
}

export const pad = new Pad();
