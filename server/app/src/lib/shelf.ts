// The Watchlist as a shelf: which title is off it tonight, and which shelf the others stand on.
import { api, type Item, type Watchlist, type WatchNote } from './api';
import { clock } from './i18n.svelte';
import { whenClose } from './covers';

export interface Shelf { id: string; name: string; items: Item[] }

const MIN = 60;
const LONG = 2 * 60 * MIN;
const left = (i: Item) => (i.duration ? Math.max(0, i.duration - (i.position ?? 0)) : null);

/** When it's over if it starts now, counted as Usher's pick does: getting settled, and trailers unless it goes on from the middle. */
export function endsAt(i: Item, now: number, trailers: number): number | null {
  const s = left(i);
  return s == null ? null : now + (5 + (i.position ? 0 : Math.min(3, Math.max(0, trailers)) * 2.5)) * 60_000 + s * 1000;
}

/** In the evening: when it has to be over ("23:00", from Usher's pick). By day there is no limit. */
export function bedtime(now: number, endBy: string): number | null {
  const d = new Date(now), h = d.getHours();
  if (h < 17 && h >= 5) return null;
  const [hh, mm] = endBy.split(':').map(Number);
  if (!Number.isFinite(hh)) return null;
  const by = new Date(now);
  by.setHours(hh, mm || 0, 0, 0);
  // An hour past midnight belongs to the evening before it.
  if (h >= 17 && hh < 12) by.setDate(by.getDate() + 1);
  if (h < 5 && hh >= 12) by.setDate(by.getDate() - 1);
  return by.getTime();
}

/** The same title all evening: what friends sent and what just arrived come first more often. */
function chance(id: string, day: string) {
  let h = 2166136261;
  for (const c of day + id) h = Math.imul(h ^ c.charCodeAt(0), 16777619);
  h = Math.imul(h ^ (h >>> 15), 2246822519);
  return ((h ^ (h >>> 13)) >>> 0) / 2 ** 32;
}

export function tonight(items: Item[], about: Record<string, WatchNote>, now: number, by: number | null, trailers: number, skip: string[]): Item | null {
  const films = items.filter((i) => i.kind === 'movie' && i.playable);
  const all = films.length ? films : items;
  const rest = all.filter((i) => !skip.includes(i.id));
  const pool = rest.length ? rest : all;
  // Past the usual end, something short.
  const until = by == null ? null : by > now ? by : now + 105 * 60_000;
  const end = (i: Item) => endsAt(i, now, trailers) ?? Infinity;
  const fits = until == null ? pool : pool.filter((i) => end(i) <= until);
  if (!fits.length) return [...pool].sort((a, b) => end(a) - end(b))[0] ?? null;
  const day = new Date(now - 5 * 3600_000).toDateString();
  const score = (i: Item) => chance(i.id, day) + (about[i.id]?.from ? 0.5 : 0) + (about[i.id]?.arrived ? 0.35 : 0) + (i.position ? 0.25 : 0);
  return [...fits].sort((a, b) => score(b) - score(a))[0];
}

/** Every title stands in one place only. */
export function shelves(list: Watchlist, off: Item | null): Shelf[] {
  const s: Record<string, Item[]> = { short: [], long: [], more: [], series: [], friends: [], new: [] };
  for (const i of list.items) {
    if (i.id === off?.id) continue;
    const n = list.about?.[i.id], t = left(i);
    s[n?.from ? 'friends' : n?.arrived ? 'new' : i.kind === 'show' ? 'series' : t == null ? 'more' : t <= LONG ? 'short' : 'long'].push(i);
  }
  return [
    { id: 'short', name: 'Under two hours', items: s.short },
    { id: 'long', name: 'Make an evening of it', items: s.long },
    { id: 'more', name: 'More movies', items: s.more },
    { id: 'series', name: 'Series', items: s.series },
    { id: 'friends', name: 'From friends', items: s.friends },
    { id: 'new', name: 'Just in', items: s.new },
    { id: 'away', name: 'Not in Lightcone yet', items: [...list.saved, ...list.offServer] },
  ].filter((x) => x.items.length);
}

/** The line under a case. */
export function why(i: Item, n: WatchNote | undefined, now: number, trailers: number): string {
  if (i.notInLibrary) return n?.votes ? (n.votes === 1 ? 'Requested, 1 vote' : `Requested, ${n.votes} votes`) : i.request === 'open' ? 'Requested' : i.year ? String(i.year) : '';
  if (n?.arrived && i.added) {
    const days = Math.round((new Date(now).setHours(0, 0, 0, 0) - new Date(i.added).setHours(0, 0, 0, 0)) / 86_400_000);
    return days <= 0 ? 'Arrived today' : days === 1 ? 'Arrived yesterday' : `Arrived ${days} days ago`;
  }
  if (i.kind === 'show') return i.unwatched ? (i.unwatched === 1 ? '1 episode to go' : `${i.unwatched} episodes to go`) : i.year ? String(i.year) : '';
  const end = endsAt(i, now, trailers);
  return end ? `Ends around ${clock(new Date(end))}` : i.year ? String(i.year) : '';
}

// ---- spines ----

const tints = new Map<string, HTMLCanvasElement | null>();

/**
 * Svelte action: paints a canvas with a poster's colours from top to bottom, for the spine of its case.
 * The picture is drawn a few dots large and the browser smooths it out, which costs nothing, unlike a blur.
 */
export function spine(node: HTMLCanvasElement, src: string | null | undefined) {
  let stop = () => {};
  const paint = (from: HTMLCanvasElement) => {
    node.width = from.width;
    node.height = from.height;
    node.getContext('2d')!.drawImage(from, 0, 0);
  };
  const start = (url: string | null | undefined) => {
    stop();
    stop = () => {};
    node.width = 1; // empty: the title's own colour shows
    if (!url) return;
    const had = tints.get(url);
    if (had) return paint(had);
    if (had === null) return;
    let on = true;
    const un = whenClose(node, () => {
      const pic = new Image();
      pic.decoding = 'async';
      pic.onload = () => {
        const c = document.createElement('canvas');
        c.width = 3;
        c.height = 14;
        const g = c.getContext('2d');
        if (!g) return;
        g.imageSmoothingQuality = 'high';
        // The left part of the sleeve, as if it ran on round the edge.
        g.drawImage(pic, 0, 0, pic.naturalWidth * 0.5, pic.naturalHeight, 0, 0, 3, 14);
        tints.set(url, c);
        if (on) paint(c);
      };
      pic.onerror = () => tints.set(url, null);
      pic.src = url;
    });
    stop = () => { on = false; un(); };
  };
  start(src);
  return { update: start, destroy: () => stop() };
}
