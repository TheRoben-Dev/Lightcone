import { music } from './music.svelte';
// Shared item actions (tile menu, detail page, player).
import { api, type Item, type Season, type SeasonOf, type Ticket } from './api';
import { app, itemPath } from './store.svelte';

export function play(item: Item, fromStart = false) {
  if (item.kind === 'track') {
    void music.playTrack(item);
    return;
  }
  app.navigate(`/play/${encodeURIComponent(item.id)}${fromStart ? '?start=0' : ''}`);
}

/** Random episodes of a show, one after another. */
export async function shuffleShow(show: Item) {
  try {
    const first = await api.next({ shuffle: show.id });
    if (!first) return;
    shufflePlayed.clear();
    app.navigate(`/play/${encodeURIComponent(first.id)}?start=0&shuffle=${encodeURIComponent(show.id)}`);
  } catch (e) {
    app.notify((e as Error).message, 'error');
  }
}
/** Episodes this shuffle already played. */
export const shufflePlayed = new Set<string>();

/** A collection is always drawn as DVD cases, so a shelf of them has one size: a few of its titles, or one case with the artwork it has (or none). */
export const casesOf = (i: Item) => (i.kind !== 'collection' ? null : i.covers?.length ? i.covers : [i.poster ?? '']);

/** A collection or festival night: its films back to back, starting with `first`. */
export function playList(list: Item, first: Item, fromStart = false) {
  app.navigate(`/play/${encodeURIComponent(first.id)}?list=${encodeURIComponent(list.id)}${fromStart ? '&start=0' : ''}`);
}

const MY_PREFIX = 'collection:user:';
export const isMyCollection = (id: string) => id.startsWith(MY_PREFIX);
export const myCollectionId = (id: string) => id.slice(MY_PREFIX.length);

export const toggleWatched = (item: Item) => markWatched(item, !item.watched);

/** Marks a title seen or not, or one season of a show. */
export async function markWatched(item: Item, on: boolean, part?: Season): Promise<Item | null> {
  if (!on && item.kind === 'show' && !confirm(part ? `Mark all of ${part.title} unwatched? Your reviews stay.` : `Mark every episode of “${item.title}” unwatched? Your reviews stay.`)) return null;
  try {
    const { item: updated, ticket, review, show, season, whole } = await api.setWatched(item.id, on, undefined, part?.key);
    if (ticket || review) {
      // A movie: its ticket and the stars, as after playing it. A show that's now seen: the stars.
      // The card says enough, so no toast.
      app.review = { item: show ?? updated, ticket: ticket ?? null, rate: review, season, whole };
    } else if (part) {
      app.notify(on ? `Marked ${part.title} watched` : `Marked ${part.title} unwatched`, 'good');
    } else {
      app.notify(on ? `Marked “${item.title}” watched` : `Marked “${item.title}” unwatched`, 'good');
    }
    app.dirty++;
    return updated;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return null;
  }
}

/** Back to the start: a title that was begun, or everything seen of a show or one of its seasons. */
export async function resetProgress(item: Item, part?: Season): Promise<Item | null> {
  if (item.kind === 'show' && !confirm(part ? `Start ${part.title} over? All of it is marked unwatched. Your reviews stay.` : `Start “${item.title}” over? Every episode is marked unwatched. Your reviews stay.`)) return null;
  try {
    const updated = await api.resetProgress(item.id, part?.key);
    app.notify('Progress reset', 'good');
    app.dirty++;
    return updated;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return null;
  }
}

/** Out of Continue watching until more of it is watched. What was seen, and how far, stays. */
export async function leaveContinue(item: Item) {
  const set = async (on: boolean) => {
    try {
      await api.setContinue(item.id, on);
      if (!on) app.notify('Removed from Continue watching', 'good', () => void set(true));
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  };
  await set(false);
}

/** Stars and a few words about a movie, a show or one of its seasons, for yourself or for the people who follow you. */
export function writeReview(item: Item, ticket: Ticket | null = null, season: SeasonOf | null = null) {
  app.review = { item, ticket, rate: true, again: !!ticket, season };
}

/** A film Lightcone doesn't have: ask when it was seen, or open the memory of it. */
export async function seenElsewhere(item: Item) {
  if (!item.watched) {
    app.seeing = item;
    return;
  }
  try {
    const t = (await api.tickets()).find((x) => x.itemId === item.id);
    if (t) app.memory = t;
    else app.dirty++;
  } catch (e) {
    app.notify((e as Error).message, 'error');
  }
}

export async function toggleWatchlist(item: Item): Promise<Item | null> {
  try {
    const updated = await api.setWatchlist(item.id, !item.onWatchlist);
    app.notify(updated.onWatchlist ? 'Added to your watchlist' : 'Removed from your watchlist', 'good');
    app.dirty++;
    return updated;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return null;
  }
}

/** Asks the server's owner to add a title (or some seasons of a show). */
export async function requestTitle(id: string, title: string, seasons: number[] = []): Promise<boolean> {
  try {
    await api.request(id, seasons);
    app.notify(`Asked for “${title}”`, 'good');
    app.dirty++;
    return true;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return false;
  }
}

export async function withdrawRequest(id: string): Promise<boolean> {
  try {
    await api.withdrawRequest(id.replace(/^tmdb:/, ''));
    app.notify('Request taken back');
    app.dirty++;
    return true;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return false;
  }
}

/** "season 4", "seasons 4, 5 and 6". */
export function seasonList(n: number[]): string {
  return n.length === 1 ? `season ${n[0]}` : `seasons ${n.slice(0, -1).join(', ')} and ${n[n.length - 1]}`;
}

export function openItem(item: Item) {
  app.tapped = item;
  app.navigate(itemPath(item.id));
}

/** Svelte action: a box to write in grows with what is written. */
export function fit(el: HTMLTextAreaElement, _: string) {
  const go = () => {
    if (!el.value) return void (el.style.height = '');
    el.style.height = 'auto';
    el.style.height = `${Math.min(130, el.scrollHeight)}px`;
  };
  go();
  return { update: go };
}
