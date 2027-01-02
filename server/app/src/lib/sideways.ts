// Rows that run off the side, for people with a plain mouse: touch and trackpads move them already.
// Such a row can be dragged, has an arrow at each end that has more, and a low one (season buttons,
// filters) also follows the wheel. Nothing changes for touch or on TVs.
import { still } from './motion';

const SVG = (d: string) => `<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="${d}"/></svg>`;
/** Lower than this is a strip of buttons, not a shelf of covers. */
const LOW = 90;

/** When the wheel last turned, anywhere: a page rolling by isn't meant for the strip that passes under the cursor. */
let rolled = 0;
let rolledOn: HTMLElement | null = null;
if (typeof window !== 'undefined')
  window.addEventListener('wheel', (e) => {
    const on = (e.target as Element | null)?.closest?.<HTMLElement>('[data-sideways]') ?? null;
    if (e.timeStamp - rolled > 250) rolledOn = on;
    rolled = e.timeStamp;
  }, { capture: true, passive: true });

type Options = {
  /** What is chosen. Whenever it changes, the row's `.on` button comes into view. */
  at?: unknown;
  /** False for a row that draws its own arrows. */
  arrows?: boolean;
};

/** Svelte action for an element with overflow-x: auto. */
export function sideways(node: HTMLElement, options: Options = {}) {
  node.dataset.sideways = '';
  let at = options.at;
  const end = () => node.scrollWidth - node.clientWidth;
  const smooth = (left: number) => node.scrollTo({ left, behavior: still() ? 'auto' : 'smooth' });

  // ---- arrows ----
  const arrows = options.arrows === false ? [] : [-1, 1].map((way) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.tabIndex = -1;
    b.setAttribute('aria-hidden', 'true');
    b.className = 'side-go';
    b.innerHTML = SVG(way < 0 ? 'M15 18l-6-6 6-6' : 'M9 18l6-6-6-6');
    b.onclick = () => smooth(node.scrollLeft + way * node.clientWidth * 0.8);
    return b;
  });
  node.after(...arrows);
  let frame = 0;
  const look = () => { frame ||= requestAnimationFrame(place); };
  function place() {
    frame = 0;
    const more = [node.scrollLeft > 4, node.scrollLeft < end() - 4];
    const low = node.offsetHeight < LOW;
    node.classList.toggle('side-low', low && arrows.length > 0);
    node.classList.toggle('side-before', more[0]);
    node.classList.toggle('side-after', more[1]);
    if (!arrows.length) return;
    const css = getComputedStyle(node);
    const [top, bottom] = [parseFloat(css.paddingTop), parseFloat(css.paddingBottom)];
    const size = low ? 34 : 42;
    const y = node.offsetTop + top + (node.offsetHeight - top - bottom - size) / 2;
    const gap = [parseFloat(css.paddingLeft), parseFloat(css.paddingRight)].map((p) => Math.max(0, p - size / 2));
    const x = [node.offsetLeft + gap[0], node.offsetLeft + node.offsetWidth - gap[1] - size];
    arrows.forEach((b, i) => {
      b.classList.toggle('more', more[i]);
      b.classList.toggle('low', low);
      b.style.left = `${x[i]}px`;
      b.style.top = `${y}px`;
    });
  }
  const near = (e: PointerEvent) => {
    look();
    const over = e.type === 'pointerenter' || arrows.includes(e.relatedTarget as HTMLButtonElement);
    for (const b of arrows) b.classList.toggle('near', over);
  };
  // What loads above the row moves it, which shows in the parent's height.
  const size = new ResizeObserver(look);
  size.observe(node);
  if (node.parentElement) size.observe(node.parentElement);
  const parts = new MutationObserver(look);
  parts.observe(node, { childList: true, subtree: true, characterData: true });

  // ---- drag ----
  let from: { id: number; x: number; left: number } | null = null;
  let dragged = false;
  let speed = 0, lastX = 0, lastT = 0;
  const down = (e: PointerEvent) => {
    dragged = false;
    if (e.pointerType !== 'mouse' || e.button !== 0 || end() < 2) return;
    if ((e.target as Element).closest('input, textarea, select')) return;
    from = { id: e.pointerId, x: e.clientX, left: node.scrollLeft };
    speed = 0;
    lastX = e.clientX;
    lastT = e.timeStamp;
  };
  const move = (e: PointerEvent) => {
    if (!from || e.pointerId !== from.id) return;
    if (!(e.buttons & 1)) return up();
    if (!dragged) {
      if (Math.abs(e.clientX - from.x) < 6) return;
      dragged = true;
      node.setPointerCapture(from.id);
      node.classList.add('side-drag');
    }
    const dt = e.timeStamp - lastT;
    if (dt > 0) speed = 0.6 * speed + 0.4 * ((lastX - e.clientX) / dt);
    lastX = e.clientX;
    lastT = e.timeStamp;
    node.scrollLeft = from.left + from.x - e.clientX;
  };
  const up = (e?: PointerEvent) => {
    if (!from) return;
    from = null;
    if (!dragged) return;
    node.classList.remove('side-drag');
    // Let go while moving: it rolls on a little.
    if (e && e.timeStamp - lastT < 60 && Math.abs(speed) > 0.2 && !still()) smooth(node.scrollLeft + speed * 220);
  };
  /** The end of a drag isn't a click on whatever was under the cursor. */
  const click = (e: MouseEvent) => {
    if (!dragged || !e.detail) return;
    dragged = false;
    e.preventDefault();
    e.stopImmediatePropagation();
  };
  const noGhost = (e: Event) => { if (from) e.preventDefault(); };

  // ---- wheel ----
  let goal = 0, turned = -1e4;
  const wheel = (e: WheelEvent) => {
    if (e.ctrlKey || e.shiftKey || Math.abs(e.deltaX) > Math.abs(e.deltaY) || !e.deltaY) return;
    if (rolledOn !== node || end() < 2 || node.offsetHeight >= LOW) return;
    const going = e.timeStamp - turned < 250;
    const by = e.deltaY * (e.deltaMode === 1 ? 33 : e.deltaMode === 2 ? node.clientWidth : 1);
    const start = going ? goal : node.scrollLeft;
    const next = Math.max(0, Math.min(end(), start + by));
    // At its end the row lets the page have the wheel, but not in the middle of a turn.
    if (Math.abs(next - start) < 1 && !going) return;
    e.preventDefault();
    if (Math.abs(next - start) < 1 && Math.abs(by) < 1) return;
    if (next !== start || !going) turned = e.timeStamp;
    goal = next;
    if (Math.abs(by) < 40) node.scrollLeft = next;
    else smooth(next);
  };

  // ---- what is chosen ----
  function show(gently: boolean) {
    const on = node.querySelector<HTMLElement>('.on');
    if (!on) return;
    const a = node.getBoundingClientRect(), b = on.getBoundingClientRect();
    const left = node.scrollLeft + b.left + b.width / 2 - a.left - a.width / 2;
    if (gently) smooth(left);
    else node.scrollLeft = left;
  }
  let first = 0;
  if (at !== undefined) first = requestAnimationFrame(() => show(false));

  const on: [string, (e: never) => void, AddEventListenerOptions?][] = [
    ['scroll', look, { passive: true }], ['pointerenter', near], ['pointerleave', near],
    ['pointerdown', down], ['pointermove', move], ['pointerup', up], ['pointercancel', up],
    ['click', click, { capture: true }], ['dragstart', noGhost], ['wheel', wheel, { passive: false }],
  ];
  for (const [name, fn, how] of on) node.addEventListener(name, fn as EventListener, how);
  look();
  return {
    update(next: Options = {}) {
      if (next.at === at) return;
      at = next.at;
      cancelAnimationFrame(first);
      first = requestAnimationFrame(() => show(true));
    },
    destroy() {
      cancelAnimationFrame(frame);
      cancelAnimationFrame(first);
      size.disconnect();
      parts.disconnect();
      for (const [name, fn, how] of on) node.removeEventListener(name, fn as EventListener, how);
      for (const b of arrows) b.remove();
    },
  };
}
