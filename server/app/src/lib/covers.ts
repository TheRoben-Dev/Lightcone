// Cover art that never loads in twice. A cover that has been on screen keeps its picture element, so
// going back puts the very same, already decoded picture up in the first frame. New covers are
// fetched well before they scroll into view. Between visits the service worker keeps them (sw.js).
import { tv } from './tv/shell.svelte';

/** Finished pictures that no page shows right now, least recently used first. One per address. */
const spare = new Map<string, HTMLImageElement>();
const keep = () => (tv.on ? 120 : matchMedia('(pointer: coarse)').matches ? 350 : 800);
/** Everything that finished loading during this visit. */
const known = new Set<string>();

export const seen = (src?: string | null) => !!src && known.has(src);

function put(src: string, img: HTMLImageElement) {
  spare.delete(src);
  spare.set(src, img);
  if (spare.size > keep()) spare.delete(spare.keys().next().value!);
}

/** Another person signed in, or no one: let go of all of it. `device` also clears what is stored on it. */
export function dropCovers(device = false) {
  spare.clear();
  known.clear();
  if (device && 'caches' in window) void caches.delete('lightcone-covers-v1').catch(() => {});
}

const waiting = new Map<Element, Set<() => void>>();
let watcher: IntersectionObserver | null = null;
/** Calls `fn` once when the element is within about two screens of view. */
export function whenClose(el: Element, fn: () => void) {
  watcher ??= new IntersectionObserver(
    (list) => {
      for (const e of list) {
        if (!e.isIntersecting) continue;
        const fns = waiting.get(e.target);
        waiting.delete(e.target);
        watcher!.unobserve(e.target);
        fns?.forEach((f) => f());
      }
    },
    // The second one is for lists that scroll inside a window of their own (a title's).
    { rootMargin: '1600px 400px', scrollMargin: '900px 0px' } as IntersectionObserverInit,
  );
  const fns = waiting.get(el) ?? new Set();
  fns.add(fn);
  waiting.set(el, fns);
  watcher.observe(el);
  return () => {
    fns.delete(fn);
    if (!fns.size && waiting.get(el) === fns) {
      waiting.delete(el);
      watcher!.unobserve(el);
    }
  };
}

export interface CoverOptions { src: string; onload?: () => void; onerror?: () => void }

/** Svelte action: shows a picture inside the node. */
export function cover(node: HTMLElement, options: CoverOptions) {
  let o = options;
  let img: HTMLImageElement | null = null;
  let forget = () => {};

  function show() {
    const src = o.src;
    const old = spare.get(src);
    if (old) {
      spare.delete(src);
      img = old;
      node.replaceChildren(old);
      o.onload?.();
      return;
    }
    const pic = (img = new Image());
    pic.alt = '';
    pic.draggable = false;
    const again = known.has(src);
    // Decoded before it is painted when it was here before; otherwise in its own time.
    pic.decoding = again ? 'sync' : 'async';
    if (!again) pic.style.opacity = '0';
    const start = () => {
      const from = performance.now();
      pic.onload = () => {
        known.add(src);
        // Fade in only what really had to come over the network.
        if (!again && performance.now() - from > 150) pic.style.transition = 'opacity 0.2s';
        pic.style.opacity = '';
        pic.decoding = 'sync';
        if (img === pic) o.onload?.();
      };
      pic.onerror = () => img === pic && o.onerror?.();
      pic.src = src;
    };
    node.replaceChildren(pic);
    if (again) start();
    // A shelf counts as a whole: its covers off to the right are fetched along with the first ones.
    else forget = whenClose(node.closest('.scroll-x') ?? node.parentElement ?? node, start);
  }

  function hide() {
    forget();
    forget = () => {};
    if (img?.complete && img.naturalWidth) {
      img.style.transition = img.style.opacity = '';
      put(o.src, img);
    }
    img = null;
  }

  show();
  return {
    update(next: CoverOptions) {
      if (next.src === o.src) {
        o = next;
        return;
      }
      hide();
      o = next;
      show();
    },
    destroy: hide,
  };
}

/** Gets covers ready for a page that isn't open yet, a few at a time behind everything else. */
export async function readyCovers(list: (string | null | undefined)[], go: () => boolean) {
  const todo = [...new Set(list)].filter((s): s is string => !!s && !known.has(s));
  const next = async () => {
    for (let src = todo.shift(); src && go(); src = todo.shift()) {
      const pic = new Image();
      pic.alt = '';
      pic.draggable = false;
      pic.decoding = 'sync';
      pic.setAttribute('fetchpriority', 'low');
      const here = src;
      await new Promise<void>((done) => {
        pic.onload = () => {
          known.add(here);
          put(here, pic);
          done();
        };
        pic.onerror = () => done();
        pic.src = here;
      });
    }
  };
  await Promise.all([next(), next(), next()]);
}
