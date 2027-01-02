// Watching now: what friends have on at this moment, asking to join them, and answering who asks to join you.
// A yes makes it a watch party (lib/party), which both end up in.
import { del, get, post, put, type Item } from './api';
import { live } from './live';
import { joinParty, partyPath, room } from './party.svelte';
import type { By } from './social.svelte';
import { app } from './store.svelte';

export interface Watcher {
  /** More than one when they are in the same watch party. */
  who: By[];
  item: Item;
  position: number; duration: number; paused: boolean;
  /** On a TV, where nobody can join. */
  cast: boolean;
  /** In a watch party. */
  together: boolean;
  /** One you were asked to: no need to ask. */
  party?: string | null;
  /** You asked, or were told not now. */
  ask?: 'asked' | 'no' | null;
}
export interface MyWatching { on: boolean; hidden: { id: string; title: string; year?: number | null; poster?: string | null }[] }
interface JoinAsk { id: string; who: By }

/** What hiding goes by: an episode stands for its show. */
export const aboutOf = (i: Item) => (i.kind === 'episode' && i.parentId ? i.parentId : i.id);

class Watching {
  now = $state.raw<Watcher[]>([]);
  /** You show friends what you watch. Null until the server said. */
  mine = $state.raw<MyWatching | null>(null);
  /** People who want to watch with you. */
  asks = $state.raw<JoinAsk[]>([]);
  busy = $state(false);
  /** The player, while it is there: where the film is. */
  place: (() => number) | null = null;
  /** Who this window asked, so that a yes opens the party here and not in every window. */
  private asked = new Set<string>();
  private visit = 0;

  async refresh() {
    if (!app.account) return;
    const mine = this.visit;
    try {
      const r = await get<{ on: boolean; now: Watcher[] }>('/api/watching');
      if (mine === this.visit) this.now = r.now;
    } catch {
      /* next time */
    }
  }
  async lookAsks() {
    if (!app.account) return;
    const mine = this.visit;
    try {
      const r = await get<JoinAsk[]>('/api/watching/asks');
      if (mine === this.visit) this.asks = r;
    } catch {
      /* next time */
    }
  }
  async load() {
    const mine = this.visit;
    try {
      const r = await get<MyWatching>('/api/watching/mine');
      if (mine === this.visit) this.mine = r;
    } catch {
      /* next time */
    }
  }
  async save(b: { on?: boolean; hide?: string; show?: string }) {
    try {
      this.mine = await put<MyWatching>('/api/watching/mine', b);
      return true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return false;
    }
  }
  hides(i: Item) {
    return !!this.mine?.hidden.some((h) => h.id === aboutOf(i));
  }
  async hide(i: Item, on: boolean) {
    const name = i.kind === 'episode' ? i.parentTitle ?? i.title : i.title;
    if (await this.save(on ? { hide: aboutOf(i) } : { show: aboutOf(i) })) app.notify(on ? `Friends won’t see you watching “${name}”` : `Friends can see you watching “${name}” again`, 'good');
  }

  async ask(w: Watcher) {
    if (this.busy) return;
    this.busy = true;
    const id = w.who[0].id;
    try {
      if (w.party) await joinParty(w.party);
      else if (w.ask === 'asked') {
        this.asked.delete(id);
        await del(`/api/watching/${encodeURIComponent(id)}/ask`);
      } else {
        this.asked.add(id);
        await post(`/api/watching/${encodeURIComponent(id)}/ask`);
      }
    } catch (e) {
      this.asked.delete(id);
      app.notify((e as Error).message, 'error');
    } finally {
      this.busy = false;
      void this.refresh();
    }
  }
  /** The answer to what you asked. */
  heard(a: { who: string; name: string; party?: string | null }) {
    const here = this.asked.delete(a.who);
    void this.refresh();
    if (!here) return;
    if (!a.party) app.notify(`${a.name} can’t have company right now`);
    // Something else is on by now: a card leads there instead.
    else if (app.route.name !== 'play') {
      app.notify(`${a.name} lets you in`, 'good');
      void joinParty(a.party);
    } else app.notify(`${a.name} lets you in. The party is waiting when you’re done here.`, 'good');
  }

  async answer(a: JoinAsk, yes: boolean) {
    if (this.busy) return;
    this.busy = true;
    try {
      const r = await post<{ party?: string; item?: string }>(`/api/watching/asks/${encodeURIComponent(a.id)}`, { yes, position: this.place?.() });
      this.asks = this.asks.filter((x) => x.id !== a.id);
      if (r.party && r.item && room.id !== r.party) {
        this.start = r.party;
        app.navigate(partyPath(r.party, r.item), true);
      }
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void this.lookAsks();
    } finally {
      this.busy = false;
    }
  }
  /** A party made out of your own film: it goes on by itself once it is open. */
  start = '';

  reset() {
    this.visit++;
    this.now = [];
    this.mine = null;
    this.asks = [];
    this.asked.clear();
    this.start = '';
  }
}
export const watching = new Watching();
live.on<{ who: string; name: string; party?: string | null }>('letin', (a) => watching.heard(a));
