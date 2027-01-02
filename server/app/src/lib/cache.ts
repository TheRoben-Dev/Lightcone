// What the tabs showed last, kept in memory only (nothing from the library is stored on the device):
// a tab opens with it at once, and is brought up to date behind it.
import { getText } from './api';
import { dropCovers, readyCovers } from './covers';
import { app } from './store.svelte';

interface Page { text: string; data: unknown; asked: number }
const pages = new Map<string, Page>();
const flying = new Map<string, { dirty: number; answer: Promise<Page | null> }>();
const KEEP = 60;
let asks = 0;
let visit = 0;

/** The last answer for this address, if there is one. */
export function peek<T>(path: string): T | undefined {
  return pages.get(path)?.data as T | undefined;
}

/** The last answers for a list that grows, from its first part on, as far as there are any. */
export function peekParts<T>(path: (page: number) => string): T[] {
  const parts: T[] = [];
  for (let p = peek<T>(path(1)); p; p = peek<T>(path(parts.length + 1))) parts.push(p);
  return parts;
}

/**
 * Asks the server and returns the newest answer. An unchanged answer is the same object as before, so
 * assigning it draws nothing again. Null when someone else signed in meanwhile.
 */
export async function fresh<T>(path: string, within?: number): Promise<{ data: T } | null> {
  const now = flying.get(path);
  // Something changed since that one was asked: it may hold the old state.
  if (now && now.dirty === app.dirty) return (await now.answer) as { data: T } | null;
  const answer = ask(path, within);
  const mine = { dirty: app.dirty, answer };
  flying.set(path, mine);
  try {
    return (await answer) as { data: T } | null;
  } finally {
    if (flying.get(path) === mine) flying.delete(path);
  }
}

async function ask(path: string, within?: number): Promise<Page | null> {
  const asked = ++asks, mine = visit;
  const text = await getText(path, within);
  if (mine !== visit) return null;
  let page = pages.get(path);
  if (page && page.asked > asked) return page;
  if (page?.text === text) page.asked = asked;
  else page = { text, data: text ? JSON.parse(text) : null, asked };
  pages.delete(path); // to the back of the queue: the least used goes first
  pages.set(path, page);
  if (pages.size > KEEP) pages.delete(pages.keys().next().value!);
  return page;
}

/** Another person, or none: nothing of the last one stays. */
export function forgetPages() {
  visit++;
  pages.clear();
  dropCovers();
  flying.clear();
}

export type LibraryView = { sort: string; desc: boolean; filter: string };
/** How this device last sorted and filtered Movies or Shows. */
export function libraryView(kind: string): LibraryView {
  try {
    const v = JSON.parse(localStorage.getItem(`lc.lib.${kind}`) ?? 'null');
    if (v?.sort) return { sort: v.sort, desc: !!v.desc, filter: v.filter ?? 'All' };
  } catch {
    /* private mode */
  }
  return { sort: 'Title', desc: false, filter: 'All' };
}

export const paths = {
  home: '/api/home',
  watchlist: '/api/watchlist',
  memories: '/api/memories',
  anime: '/api/anime',
  tickets: '/api/tickets',
  requests: '/api/requests',
  person: (id: string) => `/api/discover/person/${encodeURIComponent(id)}`,
  titlesWith: (source: string, key: string, name: string) => `/api/titleswith?source=${encodeURIComponent(source)}&key=${encodeURIComponent(key)}&name=${encodeURIComponent(name)}`,
  search: (q: string) => `/api/search?q=${encodeURIComponent(q)}`,
  discoverSearch: (q: string, page = 1) => `/api/discover/search?q=${encodeURIComponent(q)}&page=${page}`,
  discoverList: (id: string, kind: string, page = 1) => `/api/discover/list/${encodeURIComponent(id)}?kind=${kind}&page=${page}`,
  library: (kind: string, v: LibraryView) => `/api/library/${kind}?sort=${v.sort}&desc=${v.desc}&filter=${v.filter}`,
};

type Art = { poster?: string | null; covers?: string[] | null };
/** The covers a page opens with: about a screen and a half of each list on it. */
function firstCovers(page: unknown): (string | null | undefined)[] {
  const found: (string | null | undefined)[] = [];
  const list = (items: Art[] | undefined, n: number) => {
    for (const i of items?.slice(0, n) ?? []) found.push(...(i.covers?.length ? i.covers.slice(0, 3) : [i.poster]));
  };
  const p = page as { items?: Art[]; shelves?: { items: Art[] }[]; tickets?: Art[] } | { items: Art[] }[] | null | undefined;
  if (Array.isArray(p)) for (const row of p.slice(0, 5)) list(row.items, 10);
  else if (p) {
    for (const row of p.shelves?.slice(0, 4) ?? []) list(row.items, 8);
    list(p.items, 30);
    list(p.tickets, 12);
  }
  return found;
}

/** Fetches the other tabs once the first page is up, one at a time, so the first tap on each is instant too. */
export function warmTabs() {
  const mine = visit;
  setTimeout(async () => {
    const list = [paths.home, paths.library('movie', libraryView('movie')), paths.library('show', libraryView('show')), paths.anime, paths.watchlist, paths.memories];
    for (const p of list) {
      if (mine !== visit || app.playing) return;
      if (!pages.has(p)) await fresh(p).catch(() => {});
    }
    // Then their first covers, so those tabs open with their pictures in place.
    await readyCovers(list.flatMap((p) => firstCovers(peek(p))), () => mine === visit && !app.playing);
  }, 1200);
}
