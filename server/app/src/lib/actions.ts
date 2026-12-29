import { music } from './music.svelte';
// Shared item actions (tile menu, detail page, player).
import { api, type Item } from './api';
import { app, itemPath } from './store.svelte';
import { sound } from './sound';

export function play(item: Item, fromStart = false) {
  if (item.kind === 'track') {
    void music.playTrack(item);
    return;
  }
  sound.play('launch');
  app.navigate(`/play/${encodeURIComponent(item.id)}${fromStart ? '?start=0' : ''}`);
}

export async function toggleWatched(item: Item): Promise<Item | null> {
  try {
    const { item: updated, ticket, review } = await api.setWatched(item.id, !item.watched);
    if (ticket || review) {
      // A movie: its ticket and the stars, as after playing it. The card says enough, so no toast.
      app.review = { item: updated, ticket: ticket ?? null, rate: review };
    } else {
      sound.play('toggle');
      app.notify(updated.watched ? `Marked “${item.title}” watched` : `Marked “${item.title}” unwatched`, 'good');
    }
    app.dirty++;
    return updated;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return null;
  }
}

export async function toggleWatchlist(item: Item): Promise<Item | null> {
  try {
    const updated = await api.setWatchlist(item.id, !item.onWatchlist);
    sound.play('toggle');
    app.notify(updated.onWatchlist ? 'Added to your watchlist' : 'Removed from your watchlist', 'good');
    app.dirty++;
    return updated;
  } catch (e) {
    app.notify((e as Error).message, 'error');
    return null;
  }
}

export function openItem(item: Item) {
  app.navigate(itemPath(item.id));
}
