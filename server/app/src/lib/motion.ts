// How things that open and close move: quick, on the compositor (transform and opacity only), and not
// at all for people who asked for less motion. The menu and the tabs never move.
import { cubicIn, cubicOut, quintOut } from 'svelte/easing';
import type { TransitionConfig } from 'svelte/transition';

export const still = () => document.documentElement.classList.contains('reduce-motion') || matchMedia('(prefers-reduced-motion: reduce)').matches;
const ms = (n: number) => (still() ? 0 : n);

/** Where the last tap or click was: what opens grows from there. */
let at = { x: innerWidth / 2, y: innerHeight / 2 };
window.addEventListener('pointerdown', (e) => (at = { x: e.clientX, y: e.clientY }), { capture: true, passive: true });
window.addEventListener('keydown', (e) => {
  if (e.key !== 'Enter' && e.key !== ' ') return;
  const b = (e.target as HTMLElement | null)?.getBoundingClientRect?.();
  if (b?.width) at = { x: b.x + b.width / 2, y: b.y + b.height / 2 };
}, { capture: true, passive: true });

export const fadeIn = (_: Element, { duration = 220 } = {}): TransitionConfig => ({ duration: ms(duration), easing: cubicOut, css: (t) => `opacity: ${t}` });
export const fadeOut = (_: Element, { duration = 180 } = {}): TransitionConfig => ({ duration: ms(duration), easing: cubicOut, css: (t) => `opacity: ${t}` });

/** A window over the page grows out of what was clicked... */
export function growIn(node: HTMLElement, { from = 0.9, duration = 340 } = {}): TransitionConfig {
  const b = node.getBoundingClientRect();
  node.style.transformOrigin = `${Math.round(at.x - b.x)}px ${Math.round(at.y - b.y)}px`;
  return { duration: ms(duration), easing: quintOut, css: (t) => `opacity: ${Math.min(1, t * 1.6)}; transform: scale(${from + (1 - from) * t})` };
}
/** ...and goes back there, faster than it came. */
export const shrinkOut = (_: HTMLElement, { to = 0.95, duration = 170 } = {}): TransitionConfig => ({
  duration: ms(duration), easing: cubicOut, css: (t) => `opacity: ${t}; transform: scale(${to + (1 - to) * t})`,
});

/** A sheet comes up from the bottom edge. */
export const sheetIn = (_: HTMLElement, { duration = 380 } = {}): TransitionConfig => ({ duration: ms(duration), easing: quintOut, css: (_t, u) => `transform: translateY(${u * 100}%)` });
/** It leaves the same way, from where the finger let go of it. */
export function sheetOut(node: HTMLElement, { duration = 240 } = {}): TransitionConfig {
  const moved = new DOMMatrix(getComputedStyle(node).transform);
  if (moved.m41 > 0) return { duration: 0 }; // swiped away to the side already
  const down = moved.m42, all = node.offsetHeight + 40;
  return { duration: ms(duration * Math.max(0.45, 1 - down / all)), easing: down ? cubicOut : cubicIn, css: (_t, u) => `transform: translateY(${down + (all - down) * u}px)` };
}

/**
 * Svelte action: a sheet follows a finger that pulls it down from its top, and closes when let go far
 * enough down or with a flick. While its content is scrolled, a pull scrolls as usual.
 */
export function pullDown(node: HTMLElement, o: { close: () => void; scroller?: () => HTMLElement | null | undefined; on: boolean }) {
  let opt = o, x = 0, y = 0, dy = 0, last = 0, lastAt = 0, speed = 0, way: 'no' | 'maybe' | 'yes' = 'no';
  const start = (e: TouchEvent) => {
    way = 'no';
    const t = e.touches[0];
    if (!opt.on || e.touches.length !== 1 || t.clientX <= 24 || (e.target as Element).closest('input, textarea, select')) return;
    if ((opt.scroller?.() ?? node).scrollTop > 0) return;
    way = 'maybe';
    x = t.clientX; y = last = t.clientY; lastAt = e.timeStamp; dy = speed = 0;
  };
  const move = (e: TouchEvent) => {
    if (way === 'no') return;
    const t = e.touches[0], mx = t.clientX - x, my = t.clientY - y;
    if (way === 'maybe') {
      if (Math.hypot(mx, my) < 5) return;
      if (my <= Math.abs(mx)) { way = 'no'; return; }
      way = 'yes';
      y = t.clientY;
    }
    if (e.cancelable) e.preventDefault();
    dy = Math.max(0, t.clientY - y);
    if (e.timeStamp > lastAt) speed = (t.clientY - last) / (e.timeStamp - lastAt);
    last = t.clientY; lastAt = e.timeStamp;
    node.style.transition = 'none';
    node.style.transform = `translateY(${dy}px)`;
  };
  const end = (e: TouchEvent) => {
    if (way !== 'yes') return;
    way = 'no';
    if (e.type === 'touchend' && (dy > 130 || (speed > 0.5 && dy > 24))) return opt.close();
    node.style.transition = still() ? '' : 'transform 0.3s cubic-bezier(0.22, 1, 0.36, 1)';
    node.style.transform = '';
    setTimeout(() => { if (way === 'no') node.style.transition = ''; }, 320);
  };
  node.addEventListener('touchstart', start, { passive: true });
  node.addEventListener('touchmove', move, { passive: false });
  node.addEventListener('touchend', end);
  node.addEventListener('touchcancel', end);
  return { update: (n: typeof o) => { opt = n; } };
}

/** Svelte action for a list: when it's sorted or filtered another way, the new one eases in. Its first showing doesn't. */
export function eased(node: HTMLElement, o: { by: unknown; list: unknown }) {
  let was = o, waiting = false;
  return {
    update(n: typeof o) {
      if (n.by !== was.by) waiting = true;
      if (waiting && n.list !== was.list) {
        waiting = false;
        if (!still()) node.animate([{ opacity: 0.25 }, { opacity: 1 }], { duration: 240, easing: 'ease-out' });
      }
      was = n;
    },
  };
}
