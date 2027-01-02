// Watch parties. The server holds the clock: where the film is, whether it runs, and who it waits for.
// This is the party you're in on this device. The player asks it where to be (place) and tells it how
// its own picture is doing (status); everything anyone does to the film goes through act().
import { ApiError, del, get, post, type Item } from './api';
import { app } from './store.svelte';
import { live } from './live';
import type { By } from './social.svelte';
import type { Gif } from './gifs.svelte';
import type { Throw } from './house';

export interface PartyLine { seq: number; who: By; mine: boolean; text?: string | null; gif?: Gif | null; event?: 'joined' | 'left' | 'next' | null; at: string }
export interface PartyState {
  id: string; host: string; mine: boolean; me: string; hostOnly: boolean; rev: number; jump: number;
  /** Meant to run, and running: in between it waits for someone. */
  playing: boolean; running: boolean;
  started: boolean; ended: boolean; stay: boolean;
  position: number; at: number; now: number; waiting: string[];
  title: string; item: Item | null;
  members: { who: By; here: boolean; ready: boolean }[];
  invited: By[];
  last?: { no: number; who: By; what: 'play' | 'pause' | 'seek' | 'next'; position: number } | null;
  lines: PartyLine[];
  /** The reactions on them: who put which. */
  marks: { seq: number; kind: Throw; who: string[] }[];
}
export interface Thrown { id: string; kind: Throw; who: string; name: string; seed: number; house: boolean }
export interface PartyCard { id: string; host: By; mine: boolean; member: boolean; here: By[]; item: Item }
export interface PlayerStatus { ready: boolean; position: number; ended: boolean; apart: boolean }

const at = (id: string) => `/api/parties/${encodeURIComponent(id)}`;
export const partyPath = (id: string, item: string) => `/play/${encodeURIComponent(item)}?party=${encodeURIComponent(id)}`;
const engine = /Firefox/.test(navigator.userAgent) ? 'Firefox' : /Chrom/.test(navigator.userAgent) ? 'Chromium' : 'Safari';
/** How often the server hears from the player when nothing happens. */
const BEAT = 4000;

class Room {
  id = $state('');
  p = $state.raw<PartyState | null>(null);
  lines = $state.raw<PartyLine[]>([]);
  /** People and chat are open beside the film. */
  open = $state(true);
  /** What was said while they were closed. */
  unread = $state(0);
  /** The player, while it is there. */
  status: (() => PlayerStatus) | null = null;
  /** Called when the party changed, so the player follows at once. */
  moved: (() => void) | null = null;
  /** Something flies over the film. */
  thrown: ((kind: Throw, name: string, seed: number, house: boolean) => void) | null = null;
  /** What people throw is shown on this device. */
  air = $state(localStorage.getItem('party-air') !== 'off');
  acted: ((who: string, what: string, position: number) => void) | null = null;

  /** What following took on this device, for the server's log when someone says it didn't play well. */
  stats = { tuned: 0, jumps: 0, stalls: 0 };

  private skew = 0;
  private timer = 0;
  private beats = 0;
  private sent = '';
  private asking = false;
  private again = false;

  /** The server's time, in milliseconds. */
  clock = () => Date.now() + this.skew;
  /** The film runs at this moment (not before a countdown is over). */
  get run() { return !!this.p?.running && this.clock() >= this.p.at; }
  /** Where the film is now. */
  place(): number {
    const p = this.p;
    return p ? p.position + (p.running ? Math.max(0, this.clock() - p.at) / 1000 : 0) : 0;
  }
  get may() { return !this.p?.hostOnly || this.p.mine; }
  readonly host = $derived(this.p?.members.find((m) => m.who.id === this.p?.host)?.who);
  nameOf(id: string) { return this.p?.members.find((m) => m.who.id === id)?.who.name ?? ''; }

  /** Joins. Going on to the next title of the same party changes nothing here. */
  async enter(id: string): Promise<PartyState> {
    if (this.id === id && this.p) return this.p;
    this.drop();
    this.stats = { tuned: 0, jumps: 0, stalls: 0 };
    const p = await post<PartyState>(`${at(id)}/join`);
    this.id = id;
    this.open = app.size !== 'medium';
    this.take(p);
    await this.setClock(4);
    clearInterval(this.timer);
    this.beats = 0;
    this.timer = window.setInterval(() => this.beat(), 250);
    return this.p!;
  }

  /** The quickest answer of a few tells best how far this device's clock is off. */
  private async setClock(times: number) {
    let best = Infinity, skew = 0;
    for (let i = 0; i < times; i++) {
      const t0 = Date.now();
      try {
        const { now } = await get<{ now: number }>('/api/parties/clock');
        const t1 = Date.now();
        if (t1 - t0 < best) {
          best = t1 - t0;
          skew = now - (t0 + t1) / 2;
        }
      } catch {
        break;
      }
    }
    // On an unsteady connection a new measurement can be worse than the last: only one that can't agree with it counts.
    if (best < Infinity && (this.skew === 0 || Math.abs(skew - this.skew) > best / 2)) this.skew = skew;
  }

  private beat() {
    const s = this.status?.();
    if (!s || !this.id) return;
    this.beats++;
    const now = `${s.ready} ${s.ended} ${s.apart} ${this.p?.jump}`;
    if (now !== this.sent || this.beats % (BEAT / 250) === 0) void this.report();
    // A clock that drifts, or a device that slept.
    if (this.beats % 480 === 0) void this.setClock(3);
  }

  async report() {
    const s = this.status?.(), id = this.id, p = this.p;
    if (!s || !p) return;
    if (this.asking) return void (this.again = true);
    this.asking = true;
    this.sent = `${s.ready} ${s.ended} ${s.apart} ${p.jump}`;
    try {
      const got = await post<PartyState>(`${at(id)}/report`, { ...s, jump: p.jump, since: this.lines.at(-1)?.seq ?? 0, notes: `${engine}, ${this.stats.tuned} speed changes, ${this.stats.jumps} jumps, ${this.stats.stalls} stalls` });
      if (id === this.id) this.take(got);
    } catch (e) {
      if (id === this.id) await this.lost(e);
    } finally {
      this.asking = false;
      if (this.again) {
        this.again = false;
        void this.report();
      }
    }
  }

  private async lost(e: unknown) {
    const status = e instanceof ApiError ? e.status : 0;
    const id = this.id;
    if (status === 410) {
      // Away for long (a locked phone): back in, as the player is still open.
      try {
        this.take(await post<PartyState>(`${at(id)}/join`));
      } catch {
        this.over('This watch party is over.');
      }
    } else if (status === 404) this.over('This watch party is over.');
    else if (status === 409) this.over((e as Error).message);
  }
  /** The host ended it. */
  ended(id: string) {
    if (id === this.id) this.over('This watch party is over.');
  }
  /** The film goes on for you alone, from where it stands. */
  private over(why: string) {
    this.drop();
    app.notify(why);
  }

  /** The newest state of the party, from an answer or pushed by the server. */
  take(p: PartyState) {
    if (p.id !== this.id) return;
    const had = this.p;
    const last = this.lines.at(-1)?.seq ?? 0;
    const news = p.lines.filter((l) => l.seq > last);
    if (news.length) {
      this.lines = [...this.lines, ...news].slice(-300);
      if (!this.open && had) this.unread += news.filter((l) => !l.event && !l.mine).length;
    }
    if (had && p.rev < had.rev) return;
    this.p = p;
    if (had && p.last && p.last.no !== had.last?.no && p.last.who.id !== p.me) this.acted?.(p.last.who.name, p.last.what, p.last.position);
    if (had && p.item && p.item.id !== had.item?.id) app.navigate(partyPath(p.id, p.item.id), true);
    else if (had && !p.item) this.over('The party went on to a title that isn’t in your library.');
    this.moved?.();
  }

  async act(what: 'play' | 'pause' | 'seek' | 'next' | 'stay' | 'control', more: { position?: number; itemId?: string; byItself?: boolean; hostOnly?: boolean } = {}) {
    const p = this.p;
    if (!p) return;
    if (!this.may && !more.byItself && what !== 'control') {
      app.notify(`Only ${this.host?.name ?? 'the host'} controls this party`);
      return;
    }
    // Your own picture doesn't wait for the answer.
    if (what === 'pause') this.p = { ...p, position: this.place(), playing: false, running: false };
    if (what === 'seek') this.p = { ...p, position: more.position ?? 0, running: false, ended: false };
    if (what === 'pause' || what === 'seek') this.moved?.();
    try {
      this.take(await post<PartyState>(`${at(p.id)}/do`, { what, from: p.jump, ...more }));
    } catch (e) {
      if (this.id !== p.id) return;
      if (this.p && this.p.rev === p.rev) this.p = p;
      if (e instanceof ApiError && (e.status === 404 || e.status === 410)) await this.lost(e);
      else app.notify((e as Error).message, 'error');
      this.moved?.();
    }
  }
  async say(text: string, gif?: Gif) {
    this.take(await post<PartyState>(`${at(this.id)}/say`, { text, gif }));
  }
  private last = 0;
  /** Yours flies at once; the others' pictures get it from the server. */
  throw(kind: Throw) {
    const now = performance.now();
    if (!this.p || now - this.last < 320 || (kind === 'boom' && this.smoke)) return;
    this.last = now;
    if (kind === 'boom') this.blown();
    const seed = Math.floor(Math.random() * 2 ** 32);
    if (this.air) this.thrown?.(kind, '', seed, false);
    void post(`${at(this.id)}/throw`, { kind, seed }).catch(() => {});
  }
  /** The screen was just blown up: it can't be again for a while. */
  smoke = $state(false);
  private clears: ReturnType<typeof setTimeout> | undefined;
  private blown() {
    this.smoke = true;
    clearTimeout(this.clears);
    this.clears = setTimeout(() => (this.smoke = false), 20_500);
  }
  hear(t: Thrown) {
    if (t.id !== this.id) return;
    if (t.kind === 'boom' && t.who !== this.p?.me) this.blown();
    if (!this.air) return;
    if (t.who !== this.p?.me) this.thrown?.(t.kind, t.name, t.seed, false);
    if (t.house) this.thrown?.(t.kind, '', t.seed ^ 0x5bd1e995, true);
  }
  showAir(on: boolean) {
    this.air = on;
    localStorage.setItem('party-air', on ? 'on' : 'off');
  }
  async mark(seq: number, kind: Throw, on: boolean) {
    this.take(await post<PartyState>(`${at(this.id)}/mark`, { seq, kind, on }));
  }
  async invite(people: string[]) {
    this.take(await post<PartyState>(`${at(this.id)}/people`, { people }));
  }
  show(on: boolean) {
    this.open = on;
    if (on) this.unread = 0;
  }

  /** You leave; the others go on. */
  leave() {
    const id = this.id;
    this.drop();
    if (id) void post(`${at(id)}/leave`).catch(() => {}).then(() => cards.refresh());
  }
  async finish() {
    const id = this.id;
    this.drop();
    if (id) await del(at(id)).catch(() => {});
  }
  private drop() {
    clearInterval(this.timer);
    this.id = '';
    this.p = null;
    this.lines = [];
    this.unread = 0;
    this.sent = '';
  }
}
export const room = new Room();
// What others do arrives the moment it happens. The player's own reports also bring the newest state,
// so a party goes on while the line is down.
live.on<PartyState | { id: string; over: true }>('party', (p) => ('over' in p ? room.ended(p.id) : room.take(p)));
live.on<Thrown>('throw', (t) => room.hear(t));
live.onUp(() => void room.report());

/** Parties you were asked to, or left by closing the player: a card leads back to them. */
class Cards {
  all = $state.raw<PartyCard[]>([]);
  /** Put away on this device. */
  private gone = $state.raw<string[]>([]);
  readonly shown = $derived(this.all.filter((c) => !this.gone.includes(c.id) && c.here.length > 0));
  async refresh() {
    if (!app.account) return;
    try {
      this.all = await get<PartyCard[]>('/api/parties');
    } catch {
      /* next time */
    }
  }
  hide(id: string) {
    this.gone = [...this.gone, id];
  }
  reset() {
    this.all = [];
    this.gone = [];
  }
}
export const cards = new Cards();

/** Opens the player in this party. */
export async function joinParty(id: string) {
  try {
    const p = await get<PartyState>(at(id));
    if (!p.item) app.notify('This title isn’t in your library, so you can’t join.', 'error');
    else app.navigate(partyPath(id, p.item.id));
  } catch (e) {
    app.notify((e as Error).message, 'error');
    void cards.refresh();
  }
}

/** Starts one, asks these people, and opens it. */
export async function startParty(itemId: string, people: string[], position?: number, group?: string) {
  const r = await post<{ id: string; item: string }>('/api/parties', { itemId, people, position, group });
  app.navigate(partyPath(r.id, r.item));
}
