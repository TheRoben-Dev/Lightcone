// Covers lean towards the cursor and catch the light, as in Steam's library. One listener for the whole
// page, one streak of light that moves to whichever cover is under the cursor, and only transforms: the
// other covers cost nothing, and touch screens and TVs never start it.
import { still } from './motion';

const LEAN = 9; // degrees at the edge
let art: HTMLElement | null = null;
let glass: HTMLElement | null = null;
let light: HTMLElement;
/** Where the art is inside its button, which itself never moves. */
let spot = { x: 0, y: 0, w: 1, h: 1 };
let mouse = { x: 0, y: 0 };
let now = { x: 0, y: 0, on: 0 };
let frame = 0;

function make() {
  glass = document.createElement('span');
  glass.className = 'tilt-glass';
  light = document.createElement('i');
  glass.append(light);
}

function draw() {
  frame = 0;
  if (!art) return;
  const tile = art.closest('button');
  if (!tile || !art.isConnected) return leave();
  const b = tile.getBoundingClientRect();
  const x = Math.max(-1, Math.min(1, ((mouse.x - b.x - spot.x) / spot.w) * 2 - 1));
  const y = Math.max(-1, Math.min(1, ((mouse.y - b.y - spot.y) / spot.h) * 2 - 1));
  // Follows with a little weight, so it glides instead of snapping.
  now.x += (x - now.x) * 0.2;
  now.y += (y - now.y) * 0.2;
  now.on += (1 - now.on) * 0.2;
  const lean = LEAN * now.on;
  art.style.transform = `perspective(900px) rotateX(${(-now.y * lean).toFixed(2)}deg) rotateY(${(now.x * lean).toFixed(2)}deg) scale(${(1 + 0.035 * now.on).toFixed(4)})`;
  light.style.transform = `translate(${(now.x * 24).toFixed(2)}%, ${(now.y * 24).toFixed(2)}%)`;
  if (Math.abs(x - now.x) + Math.abs(y - now.y) + (1 - now.on) > 0.004) frame = requestAnimationFrame(draw);
}
const ask = () => { frame ||= requestAnimationFrame(draw); };

function enter(el: HTMLElement, tile: HTMLElement) {
  leave();
  if (!glass) make();
  for (const a of el.getAnimations()) if (a.id === 'tilt') a.cancel();
  const a = el.getBoundingClientRect(), b = tile.getBoundingClientRect();
  if (!a.width) return;
  spot = { x: a.x - b.x, y: a.y - b.y, w: a.width, h: a.height };
  art = el;
  now = { x: 0, y: 0, on: 0 };
  el.style.transition = 'none';
  el.style.willChange = 'transform';
  // A stack of cases: the light falls on the front one.
  (el.querySelector<HTMLElement>('.c0') ?? el).append(glass!);
  glass!.getAnimations().forEach((g) => g.cancel());
  glass!.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, easing: 'ease-out' });
  window.addEventListener('scroll', ask, { capture: true, passive: true });
  ask();
}

function leave() {
  if (!art) return;
  const el = art, from = el.style.transform;
  art = null;
  cancelAnimationFrame(frame);
  frame = 0;
  window.removeEventListener('scroll', ask, true);
  el.style.transform = el.style.transition = el.style.willChange = '';
  glass?.remove();
  if (from && el.isConnected) el.animate([{ transform: from }, { transform: 'perspective(900px) rotateX(0) rotateY(0) scale(1)' }], { duration: 420, easing: 'cubic-bezier(0.22, 1, 0.36, 1)', id: 'tilt' });
}

export function tiltCovers() {
  if (!matchMedia('(any-hover: hover)').matches) return;
  window.addEventListener('pointerover', (e) => {
    if (e.pointerType !== 'mouse') return;
    const tile = (e.target as Element).closest?.<HTMLElement>('button:has(> [data-tilt])') ?? null;
    const el = tile?.querySelector<HTMLElement>(':scope > [data-tilt]') ?? null;
    if (el === art) return;
    mouse = { x: e.clientX, y: e.clientY };
    if (el && tile && !still()) enter(el, tile);
    else leave();
  }, { passive: true });
  window.addEventListener('pointermove', (e) => {
    if (!art || e.pointerType !== 'mouse') return;
    mouse = { x: e.clientX, y: e.clientY };
    ask();
  }, { passive: true });
  document.documentElement.addEventListener('pointerleave', leave);
}
