// What the tabs showed last, kept in memory only (nothing from the library is stored on the device):
// a tab opens with it at once, and is brought up to date behind it.
import { getText } from './api';
import { app } from './store.svelte';

interface Page { text: string; data: unknown; asked: number }
const pages = new Map<string, Page>();
const flying = new Map<string, { dirty: number; answer: Promise<Page | null> }>();
const KEEP = 24;
let asks = 0;
let visit = 0;

/** The last answer for this address, if there is one. */
export function peek<T>(path: string): T | undefined {
  return pages.get(path)?.data as T | undefined;
}

/**
 * Asks the server and returns the newest answer. An unchanged answer is the same object as before, so
 * assigning it draws nothing again. Null when someone else signed in meanwhile.
 */
export async function fresh<T>(path: string): Promise<{ data: T } | null> {
  const now = flying.get(path);
  // Something changed since that one was asked: it may hold the old state.
  if (now && now.dirty === app.dirty) return (await now.answer) as { data: T } | null;
  const answer = ask(path);
  const mine = { dirty: app.dirty, answer };
  flying.set(path, mine);
  try {
    return (await answer) as { data: T } | null;
  } finally {
    if (flying.get(path) === mine) flying.delete(path);
  }
}

async function ask(path: string): Promise<Page | null> {
  const asked = ++asks, mine = visit;
  const text = await getText(path);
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
  flying.clear();
}

export type LibraryView = { sort: string; desc: boolean; filter: string };
/** How this device last sorted and filtered Movies, Shows or Music. */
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
  library: (kind: string, v: LibraryView) => `/api/library/${kind}?sort=${v.sort}&desc=${v.desc}&filter=${v.filter}`,
};

/** Fetches the other tabs once the first page is up, one at a time, so the first tap on each is instant too. */
export function warmTabs() {
  const mine = visit;
  setTimeout(async () => {
    const list = [paths.home, paths.library('movie', libraryView('movie')), paths.library('show', libraryView('show')), paths.anime, paths.watchlist, paths.memories];
    for (const p of list) {
      if (mine !== visit || app.playing) return;
      if (!pages.has(p)) await fresh(p).catch(() => {});
    }
  }, 1200);
}
