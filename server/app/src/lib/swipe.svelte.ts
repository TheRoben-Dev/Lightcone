// Swiping for something to watch together: everyone gets the same covers, and the first title all of them
// like becomes a watch party. The server keeps the round; this is the one you have open on this device.
import { ApiError, get, post, type Item } from './api';
import { app } from './store.svelte';
import { live } from './live';
import { joinParty } from './party.svelte';
import type { By } from './social.svelte';

export interface SwipeState {
  id: string; me: string; host: string; rev: number;
  people: { who: By; here: boolean; done: number }[];
  /** How many titles were dealt. `deck` only comes along when it was asked for. */
  count: number; deck?: Item[] | null;
  votes: Record<string, boolean>;
  match: Item | null; party?: string | null;
}
export interface SwipeCard { id: string; host: By; member: boolean }

const at = (id: string) => `/api/swipes/${encodeURIComponent(id)}`;

class Swiping {
  /** The window is open. Closing it only puts the round away: a card leads back. */
  open = $state(false);
  s = $state.raw<SwipeState | null>(null);
  deck = $state.raw<Item[]>([]);
  busy = $state(false);
  /** Swiped here, and not heard back from the server. Null: taken back. */
  private sent = $state.raw<Record<string, boolean | null>>({});
  private order = $state.raw<string[]>([]);
  private dealt = 0;
  private line: Promise<unknown> = Promise.resolve();
  cards = $state.raw<SwipeCard[]>([]);
  private gone = $state.raw<string[]>([]);
  readonly card = $derived(this.cards.find((c) => !this.gone.includes(c.id) && !(this.open && c.id === this.s?.id)));

  readonly votes = $derived.by(() => {
    const all: Record<string, boolean | null> = { ...this.s?.votes, ...this.sent };
    return all;
  });
  readonly left = $derived(this.deck.filter((i) => this.votes[i.id] == null));
  readonly others = $derived(this.s?.people.filter((p) => p.who.id !== this.s?.me) ?? []);
  readonly last = $derived(this.order.at(-1));

  private take(now: SwipeState) {
    if (!this.s || now.id !== this.s.id || now.rev < this.s.rev) return;
    this.s = now;
    if (now.deck) {
      this.deck = now.deck;
      this.dealt = now.count;
    } else if (now.count > this.dealt) {
      this.dealt = now.count;
      void this.look();
    }
    if (now.party && this.open) {
      const id = now.party;
      this.put();
      void joinParty(id);
    }
  }
  /** The newest state, deck included. */
  look = async () => {
    const id = this.s?.id;
    if (!id) return;
    try {
      this.take(await get<SwipeState>(at(id)));
    } catch (e) {
      if (e instanceof ApiError && e.status === 404 && this.s?.id === id) this.over();
    }
  };
  private begin(now: SwipeState) {
    this.sent = {};
    this.order = [];
    this.line = Promise.resolve();
    this.s = { ...now, rev: -1 };
    this.open = true;
    this.take(now);
  }
  private over() {
    const was = this.open;
    this.put();
    if (was) app.notify('This round is over.');
  }
  private put() {
    this.open = false;
    this.s = null;
    this.deck = [];
    void this.refresh();
  }

  async start(people: string[], group?: string) {
    this.begin(await post<SwipeState>('/api/swipes', { people, group }));
  }
  async join(id: string) {
    if (this.s?.id === id) this.open = true;
    try {
      this.begin(await post<SwipeState>(`${at(id)}/join`));
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void this.refresh();
    }
  }
  /** Shows at once, and the server hears it in the same order behind that. */
  vote(item: string, yes: boolean | null) {
    const id = this.s?.id;
    if (!id) return;
    this.sent = { ...this.sent, [item]: yes };
    this.order = yes === null ? this.order.filter((x) => x !== item) : [...this.order, item];
    this.line = this.line.then(async () => {
      if (this.s?.id !== id) return;
      try {
        this.take(await post<SwipeState>(`${at(id)}/vote`, { itemId: item, yes }));
      } catch (e) {
        if (e instanceof ApiError && e.status === 404) return this.over();
        app.notify((e as Error).message, 'error');
      }
      // Swiped again meanwhile: that one is still on its way.
      if (this.s?.id === id && this.sent[item] === yes) {
        const { [item]: _, ...rest } = this.sent;
        this.sent = rest;
      }
    });
  }
  undo() {
    if (this.last && !this.s?.match) this.vote(this.last, null);
  }
  private async tell(what: string, body: object) {
    const id = this.s?.id;
    if (!id || this.busy) return;
    this.busy = true;
    try {
      this.take(await post<SwipeState>(`${at(id)}/${what}`, body));
    } catch (e) {
      if (e instanceof ApiError && e.status === 404 && what !== 'more') this.over();
      else app.notify((e as Error).message, 'error');
    } finally {
      this.busy = false;
    }
  }
  goOn = () => this.tell('go-on', { itemId: this.s?.match?.id });
  without = (id: string) => this.tell('without', { id });
  more = () => this.tell('more', {});
  async watch() {
    const id = this.s?.id;
    if (!id || this.busy) return;
    this.busy = true;
    try {
      const { party } = await post<{ party: string }>(`${at(id)}/watch`, { itemId: this.s?.match?.id });
      // The news of it can have been quicker.
      if (this.s?.id === id) {
        this.put();
        await joinParty(party);
      }
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void this.look();
    } finally {
      this.busy = false;
    }
  }
  leave() {
    const id = this.s?.id;
    this.put();
    if (id) void post(`${at(id)}/leave`).catch(() => {}).then(() => this.refresh());
  }

  async refresh() {
    if (!app.account) return;
    try {
      this.cards = await get<SwipeCard[]>('/api/swipes');
    } catch {
      /* next time */
    }
  }
  hide(id: string) {
    this.gone = [...this.gone, id];
  }
  reset() {
    this.open = false;
    this.s = null;
    this.deck = [];
    this.cards = [];
    this.gone = [];
  }
  constructor() {
    live.on<SwipeState | { id: string; over: true }>('swipe', (n) => {
      if ('over' in n) {
        if (n.id === this.s?.id) this.over();
      } else if (n.id === this.s?.id) this.take(n);
      // The round you put away has found something, or somebody left it.
      if (!this.open) void this.refresh();
    });
  }
}
export const swiping = new Swiping();
