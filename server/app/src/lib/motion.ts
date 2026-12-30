// Everything on the site that opens, closes, appears, goes away or changes place moves with what is in
// this file, so it all has one feel: quick, never in the way, and not at all for people who asked for
// less motion. The side menu and the tab bar themselves never move.
//   growIn / shrinkOut   windows and cards           sheetIn / sheetOut   sheets on phones
//   fold                 a part that comes and goes  appear               one thing replacing another
//   flow                 lists and grids             grow                 a box that changes height
import { cubicInOut, cubicOut, quintOut, sineInOut } from 'svelte/easing';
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
export const fadeOut = (_: Element, { duration = 260 } = {}): TransitionConfig => ({ duration: ms(duration), easing: sineInOut, css: (t) => `opacity: ${t}` });

/** A window over the page grows out of what was clicked... */
export function growIn(node: HTMLElement, { from = 0.9, duration = 340 } = {}): TransitionConfig {
  opened = performance.now();
  const b = node.getBoundingClientRect();
  node.style.transformOrigin = `${Math.round(at.x - b.x)}px ${Math.round(at.y - b.y)}px`;
  return { duration: ms(duration), easing: quintOut, css: (t) => `opacity: ${Math.min(1, t * 1.6)}; transform: scale(${from + (1 - from) * t})` };
}
/** ...and goes back there. It eases into it: a fade that starts at full speed looks as if it just vanished. */
export const shrinkOut = (_: HTMLElement, { to = 0.9, duration = 260 } = {}): TransitionConfig => ({
  duration: ms(duration), easing: cubicInOut, css: (t) => `opacity: ${Math.min(1, t * 1.25)}; transform: scale(${to + (1 - to) * t})`,
});

/**
 * For the start of a window's own motion: opening or closing one can take the browser a slow frame or two,
 * and an animation that has already started is over by then and never seen. So it waits until frames come quickly.
 */
export function steady(e: Event) {
  const node = e.currentTarget as Element;
  const since = performance.now();
  let held: Animation[] = [], before = since, calm = 0;
  const step = () => {
    const now = performance.now(), quick = now - before < 40;
    before = now;
    calm = quick ? calm + 1 : 0;
    if (held.length && (calm > 1 || now - since > 450)) { for (const a of held) a.play(); return; }
    if (!held.length) {
      held = node.getAnimations().filter((a) => !(a instanceof CSSTransition) && a.playState === 'running' && Number(a.effect?.getTiming().duration) > 60);
      for (const a of held) a.pause();
    }
    if (node.isConnected && now - since < 1000) requestAnimationFrame(step);
    else for (const a of held) a.play();
  };
  requestAnimationFrame(step);
}

/** A sheet comes up from the bottom edge. */
export function sheetIn(_: HTMLElement, { duration = 380 } = {}): TransitionConfig {
  opened = performance.now();
  return { duration: ms(duration), easing: quintOut, css: (_t, u) => `transform: translateY(${u * 100}%)` };
}
/** It leaves the same way, from where the finger let go of it. */
export function sheetOut(node: HTMLElement, { duration = 300 } = {}): TransitionConfig {
  const moved = new DOMMatrix(getComputedStyle(node).transform);
  if (moved.m41 > 0) return { duration: 0 }; // swiped away to the side already
  const down = moved.m42, all = node.offsetHeight + 40;
  return { duration: ms(duration * Math.max(0.45, 1 - down / all)), easing: down ? cubicOut : cubicInOut, css: (_t, u) => `transform: translateY(${down + (all - down) * u}px)` };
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

/** When the last page, title or sheet opened. Parts that arrive while it does only fade in with it. */
let opened = 0;
const tv = () => document.documentElement.classList.contains('tv');

/** One thing took another's place: it eases in where that one was. */
export const appear = (_: Element, { duration = 220 } = {}): TransitionConfig => ({ duration: ms(duration), easing: cubicOut, css: (t) => `opacity: ${t}` });

/**
 * A part of a page that comes and goes. A block opens up and closes, so what is under it glides instead
 * of jumping; something in a row does the same sideways; a badge or anything that floats fades and scales.
 */
export function fold(node: Element, { duration = 240 } = {}): TransitionConfig {
  if (performance.now() - opened < 900) return appear(node);
  const el = node as HTMLElement, s = getComputedStyle(el), box = el.parentElement && getComputedStyle(el.parentElement);
  const floats = s.position === 'absolute' || s.position === 'fixed' || s.display.startsWith('inline') || s.display === 'contents' || s.display === 'none';
  const flex = !!box?.display.includes('flex');
  const row = flex && !box!.flexDirection.startsWith('column');
  if (floats && !flex || box?.display.includes('grid') || tv()) return { duration: ms(duration * 0.8), easing: cubicOut, css: (t) => `opacity: ${t}; scale: ${0.92 + 0.08 * t}` };
  const n = (v: string) => parseFloat(v) || 0;
  const gap = flex ? n(row ? box!.columnGap : box!.rowGap) : 0;
  const size = row ? el.offsetWidth : el.offsetHeight;
  if (size > 1000) return { duration: ms(duration), easing: cubicOut, css: (t) => `opacity: ${t}` };
  const [a, b] = row ? ['left', 'right'] : ['top', 'bottom'];
  const of = (p: string, e = '') => [a, b].map((side) => [`${p}-${side}${e}`, n(s.getPropertyValue(`${p}-${side}${e}`))] as const);
  const parts = [...of('padding'), ...of('margin'), ...of('border', '-width')];
  return {
    duration: ms(duration), easing: cubicOut,
    css: (t, u) => `overflow: hidden; opacity: ${Math.max(0, t * 1.4 - 0.4)}; min-${row ? 'width' : 'height'}: 0; ${row ? 'flex: none; white-space: nowrap; width' : 'height'}: ${size * t}px; `
      + parts.map(([p, x]) => `${p}: ${x * t - (p === `margin-${b}` ? gap * u : 0)}px`).join('; '),
  };
}

/** Svelte action: a box whose height jumps (a sheet with other content, a text shown in full) glides to it. */
export function grow(node: HTMLElement) {
  let was = 0, busy: Animation | null = null;
  const since = performance.now();
  const seen = new ResizeObserver(() => {
    if (busy) return;
    const now = node.offsetHeight, old = was;
    was = now;
    if (!old || Math.abs(now - old) < 24 || performance.now() - since < 450 || still() || tv()) return;
    const over = node.style.overflow;
    node.style.overflow = 'hidden';
    busy = node.animate([{ height: `${old}px` }, { height: `${now}px` }], { duration: 260, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' });
    busy.onfinish = busy.oncancel = () => { busy = null; was = node.offsetHeight; node.style.overflow = over; };
  });
  seen.observe(node);
  return { destroy: () => seen.disconnect() };
}

type Spot = { x: number; y: number; w: number; h: number };
/**
 * Svelte action for a list or grid: what is added eases in, what is removed fades where it was, and the
 * rest glides to its new place. Another list altogether eases in as a whole. Only what is in view moves,
 * so lists that grow while they are scrolled cost nothing.
 */
export function flow(node: HTMLElement) {
  let spots = new Map<Element, Spot>();
  const ghosts = new WeakSet<Node>();
  if (getComputedStyle(node).position === 'static') node.style.position = 'relative';
  const kids = () => ([...node.children] as HTMLElement[]).filter((k) => !ghosts.has(k) && k.offsetWidth !== undefined);
  const look = () => { spots = new Map(kids().slice(0, 600).map((k) => [k, { x: k.offsetLeft, y: k.offsetTop, w: k.offsetWidth, h: k.offsetHeight }])); };
  const sized = new ResizeObserver(look);
  const changed = new MutationObserver((list) => {
    const old = spots;
    const touched = new Set(list.flatMap((m) => [...m.addedNodes, ...m.removedNodes]).filter((x): x is HTMLElement => x instanceof HTMLElement && !ghosts.has(x)));
    if (!touched.size) return;
    look();
    if (still() || tv()) return;
    const at = node.getBoundingClientRect();
    const inView = (s?: Spot) => !!s && s.w > 0 && at.y + s.y + s.h > 0 && at.y + s.y < innerHeight && at.x + s.x - node.scrollLeft + s.w > 0 && at.x + s.x - node.scrollLeft < innerWidth;
    const gone = [...touched].filter((x) => x.parentNode !== node && old.has(x));
    const come = [...touched].filter((x) => x.parentNode === node && !old.has(x));
    if (!old.size || (gone.length && gone.length > old.size * 0.6)) {
      node.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 240, easing: 'ease-out' });
      return;
    }
    for (const x of gone) {
      const s = old.get(x)!;
      if (!inView(s)) continue;
      const g = x.cloneNode(true) as HTMLElement;
      ghosts.add(g);
      g.setAttribute('aria-hidden', 'true');
      g.inert = true;
      g.style.cssText += `;position:absolute;left:${s.x}px;top:${s.y}px;width:${s.w}px;height:${s.h}px;margin:0;pointer-events:none`;
      node.append(g);
      g.animate([{ opacity: 1, scale: 1 }, { opacity: 0, scale: 0.9 }], { duration: 220, easing: 'ease-in-out', fill: 'forwards' }).onfinish = () => g.remove();
    }
    for (const x of come) if (inView(spots.get(x))) x.animate([{ opacity: 0, scale: 0.94 }, { opacity: 1, scale: 1 }], { duration: 260, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' });
    for (const [x, s] of spots) {
      const o = old.get(x);
      if (!o || (o.x === s.x && o.y === s.y) || !inView(s)) continue;
      if (inView(o)) x.animate([{ translate: `${o.x - s.x}px ${o.y - s.y}px` }, { translate: '0px 0px' }], { duration: 340, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' });
      else x.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 260, easing: 'ease-out' });
    }
  });
  sized.observe(node);
  changed.observe(node, { childList: true });
  look();
  return { destroy() { sized.disconnect(); changed.disconnect(); } };
}

/** Waits for the slow first frame of something new to be over, so its motion isn't spent before anything is seen. */
function onceCalm(go: () => void) {
  const from = performance.now();
  let before = from, n = 0;
  const step = () => {
    const now = performance.now(), quick = now - before < 40;
    before = now;
    if ((++n > 1 && quick) || now - from > 220) go();
    else requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

/** Other content in the same window: it eases in at once. */
export function pageIn(node: HTMLElement | null) {
  opened = performance.now();
  if (!node || still()) return;
  const a = node.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 240, easing: 'ease-out' });
  a.pause();
  onceCalm(() => a.play());
}

/** A copy of what is in view of a page, laid out just as it is. What is out of view costs next to nothing. */
function picture(page: HTMLElement) {
  const W = innerWidth, H = innerHeight, moved: [Element, number, number][] = [];
  const copy = (el: HTMLElement): Node | null => {
    const r = el.getBoundingClientRect();
    if (r.width && r.height) {
      if (r.top > H || r.left > W) return null;
      if (r.bottom < 0 || r.right < 0) {
        const gap = el.cloneNode(false) as HTMLElement;
        gap.style.cssText += `;box-sizing:border-box;visibility:hidden;width:${r.width}px;height:${r.height}px;flex:none`;
        return gap;
      }
    }
    if (!el.childElementCount || !(el instanceof HTMLElement) || r.width * r.height < 100_000) return el.cloneNode(true);
    const c = el.cloneNode(false) as HTMLElement;
    for (const k of el.childNodes) {
      const x = k.nodeType === 1 ? copy(k as HTMLElement) : k.cloneNode();
      if (x) c.append(x);
    }
    if (el !== page && r.height) c.style.cssText += `;box-sizing:border-box;height:${r.height}px;align-content:start`;
    if (el.scrollLeft || el.scrollTop) moved.push([c, el.scrollLeft, el.scrollTop]);
    return c;
  };
  const b = page.getBoundingClientRect(), from = copy(page);
  if (!from) return null;
  const box = document.createElement('div'), sheet = document.createElement('div');
  box.className = 'page-gone';
  box.inert = true;
  box.setAttribute('aria-hidden', 'true');
  sheet.append(...from.childNodes);
  for (const i of sheet.querySelectorAll('img')) { i.decoding = 'sync'; i.loading = 'eager'; }
  sheet.style.cssText = `position:absolute;left:${b.left}px;top:${b.top}px;width:${b.width}px`;
  box.append(sheet);
  return { box, sheet, place: () => { for (const [e, x, y] of moved) { e.scrollLeft = x; e.scrollTop = y; } } };
}

let turning: (() => void) | null = null;
/**
 * From one page to another: the old one moves out and the new one follows it in, down or up the way the
 * side menu goes, or sideways. Call it just before the page changes; what it returns, just after.
 */
export function turnPage(page: HTMLElement, way: { x: number; y: number }) {
  opened = performance.now();
  turning?.();
  if (still() || tv() || document.hidden || page.style.transform) return () => {};
  const old = picture(page);
  return () => {
    if (!page.isConnected) return;
    const far = (n: number) => `${way.x * n}px ${way.y * n}px`;
    const fill = 'both', runs = [page.animate(
      [{ opacity: 0, translate: far(72), easing: 'cubic-bezier(0.16, 0.84, 0.3, 1)' }, { opacity: 1, translate: '0px 0px' }],
      { duration: 420, delay: 90, fill: 'backwards' },
    )];
    if (old) {
      page.parentElement!.insertBefore(old.box, page);
      old.place();
      runs.push(old.sheet.animate([{ opacity: 1, translate: '0px 0px' }, { opacity: 0, translate: far(-56) }], { duration: 190, easing: 'cubic-bezier(0.4, 0, 0.8, 0.6)', fill }));
    }
    for (const a of runs) a.pause();
    const end = () => { old?.box.remove(); for (const a of runs) a.cancel(); if (turning === end) turning = null; };
    turning = end;
    runs[0].onfinish = end;
    onceCalm(() => { if (turning === end) for (const a of runs) a.play(); });
  };
}
