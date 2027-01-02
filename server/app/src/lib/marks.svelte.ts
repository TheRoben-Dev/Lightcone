// What friends left in a film: reactions and comments that play at the second they were left. The player tells
// where the film is (pass), and asks for a few minutes ahead at a time, so nothing says what is still to come.
import { del, get, post } from './api';
import type { Throw } from './house';
import type { Review } from './social.svelte';
import { app } from './store.svelte';

export interface Mark { id: string; at: number; kind: Throw | 'say'; text?: string | null; by: Review['by']; mine: boolean; canDelete: boolean }
export type Hear = (kind: Throw, name: string, seed: number, big: boolean) => void;

/** How far ahead to ask, and when to ask again (seconds of film). */
const AHEAD = 300, SOON = 60;
/** Within this many seconds of each other, this many people make it the whole house. */
const TOGETHER = 6, HOUSE = 3;
/** The screen needs this long to be whole again. */
const SMOKE = 20_000;

/** The same mark looks the same every time. */
const seedOf = (id: string) => [...id].reduce((h, c) => Math.imul(h ^ c.charCodeAt(0), 0x01000193), 0x811c9dc5) >>> 0;

class Marks {
  all = $state.raw<Mark[]>([]);
  /** Play what others left. Kept on this device, like the one for watch parties. */
  on = $state(localStorage.getItem('film-marks') !== 'off');
  /** Something may fly, so there has to be something to draw it on. */
  ready = $state(false);
  /** Comments on the screen right now. */
  said = $state.raw<Mark[]>([]);
  /** The furthest this sitting got: nothing beyond it shows anywhere. */
  reached = $state(0);
  smoke = $state(false);
  readonly passed = $derived(this.all.filter((m) => m.at <= this.reached));
  /** Draws it (HouseShow). */
  thrown: Hear | null = null;
  private id = '';
  private until = 0;
  private asking = false;
  private retry = 0;
  private last: number | null = null;
  private thrownAt = 0;
  private clears = 0;
  private timers = new Set<number>();
  /** The marks with which the whole house joins in. */
  private house = new Set<string>();

  open(id: string, start: number, seen: boolean) {
    this.close();
    this.id = id;
    this.reached = seen ? Infinity : start;
    void this.look(start);
  }
  close() {
    this.id = '';
    this.all = [];
    this.said = [];
    this.until = this.retry = this.reached = 0;
    this.last = null;
    this.ready = this.smoke = false;
    this.house.clear();
    clearTimeout(this.clears);
    for (const t of this.timers) clearTimeout(t);
    this.timers.clear();
  }

  private async look(at: number) {
    if (this.asking || performance.now() < this.retry) return;
    this.asking = true;
    // Someone who has seen it may look at the whole list.
    const id = this.id, until = this.reached === Infinity ? 1e6 : at + AHEAD;
    try {
      const got = await get<Mark[]>(`/api/marks?id=${encodeURIComponent(id)}&until=${until}`);
      if (id !== this.id) return;
      this.until = until;
      this.set(got);
    } catch {
      this.retry = performance.now() + 15_000;
    } finally {
      this.asking = false;
      // Another title was opened meanwhile.
      if (this.id && id !== this.id) void this.look(this.reached === Infinity ? 0 : this.reached);
    }
  }
  private set(all: Mark[]) {
    this.all = all;
    if (all.length) this.ready = true;
    this.house.clear();
    const joined = new Map<string, number>();
    all.forEach((m, i) => {
      if (m.kind === 'say' || m.kind === 'boom' || m.at - (joined.get(m.kind) ?? -1e9) < TOGETHER * 2) return;
      const who = new Set(all.slice(0, i + 1).filter((o) => o.kind === m.kind && m.at - o.at <= TOGETHER).map((o) => o.by.id));
      if (who.size < HOUSE) return;
      joined.set(m.kind, m.at);
      this.house.add(m.id);
    });
  }

  /** The film is here now. Plays what it just went past; a jump plays nothing. */
  pass(t: number, show: boolean) {
    if (!this.id) return;
    const from = this.last;
    this.last = t;
    if (t > this.reached) this.reached = t;
    if (t > this.until - SOON) void this.look(t);
    if (!show || !this.on || from == null || t <= from || t - from > 3) return;
    for (const m of this.all) if (m.at > from && m.at <= t) this.play(m);
  }
  private play(m: Mark) {
    if (m.kind === 'say') return this.show(m);
    if (m.kind === 'boom') {
      if (this.smoke) return;
      this.blown();
    }
    const seed = seedOf(m.id);
    this.thrown?.(m.kind, m.by.name, seed, false);
    if (this.house.has(m.id)) this.thrown?.(m.kind, '', seed ^ 0x5bd1e995, true);
  }
  private show(m: Mark) {
    this.said = [...this.said.filter((s) => s.id !== m.id), m].slice(-3);
    // Long enough to read it.
    const t = window.setTimeout(() => { this.timers.delete(t); this.said = this.said.filter((s) => s !== m); }, 4500 + (m.text?.length ?? 0) * 35);
    this.timers.add(t);
  }
  private blown() {
    this.smoke = true;
    clearTimeout(this.clears);
    this.clears = window.setTimeout(() => (this.smoke = false), SMOKE);
  }

  /** Leaves something at this moment. Yours plays at once. False when it wasn't taken. */
  async leave(kind: Mark['kind'], at: number, text?: string): Promise<boolean> {
    const id = this.id, now = performance.now();
    if (!id || (kind !== 'say' && now - this.thrownAt < 320) || (kind === 'boom' && this.smoke)) return false;
    if (kind !== 'say') {
      this.thrownAt = now;
      if (kind === 'boom') this.blown();
      this.thrown?.(kind, '', Math.floor(Math.random() * 2 ** 32), false);
    }
    try {
      const m = await post<Mark>('/api/marks', { id, at, kind, text });
      if (id !== this.id) return true;
      this.set([...this.all.filter((x) => x.id !== m.id), m].sort((a, b) => a.at - b.at));
      if (kind === 'say') this.show(m);
      if (!localStorage.getItem('film-marks-told')) {
        localStorage.setItem('film-marks-told', '1');
        app.notify('Left in the film. People who follow you see it when they get here.', 'good');
      }
      return true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return false;
    }
  }
  async remove(m: Mark) {
    try {
      await del(`/api/marks/${m.id}`);
      this.set(this.all.filter((x) => x.id !== m.id));
      this.said = this.said.filter((x) => x.id !== m.id);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  turn(on: boolean) {
    this.on = on;
    if (!on) this.said = [];
    localStorage.setItem('film-marks', on ? 'on' : 'off');
  }
}
export const marks = new Marks();
