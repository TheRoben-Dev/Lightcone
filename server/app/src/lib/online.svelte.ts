// Which of your friends have Lightcone open right now. Friends are people who follow each other; about anyone
// else the server says nothing.
import { get } from './api';
import { live } from './live';
import type { With } from './messages.svelte';
import { app } from './store.svelte';

class Online {
  private all = $state.raw<Record<string, boolean>>({});
  private visit = 0;
  private asked = 0;

  /** Undefined: not a friend, so there is nothing to show. */
  of(id: string): boolean | undefined {
    return this.all[id];
  }
  /** A group is online when one of your friends in it is. */
  chat(c: With): boolean | undefined {
    if (!c.group) return this.of(c.id);
    return this.count(c) > 0 || undefined;
  }
  count(c: With) {
    return c.group?.people.filter((p) => p.id !== app.account?.id && this.all[p.id]).length ?? 0;
  }

  async refresh() {
    if (!app.account) return;
    const mine = this.visit, n = ++this.asked;
    try {
      const r = await get<Record<string, boolean>>('/api/online');
      // Only the latest answer counts.
      if (mine === this.visit && n === this.asked) this.all = r;
    } catch {
      /* next time */
    }
  }
  /** Keeps it right while something shows it. Stops with what it returns. */
  watch() {
    const off = live.on('online', () => void this.refresh());
    const stop = live.keepLooking(() => void this.refresh(), 15_000);
    return () => { off(); stop(); };
  }
  /** Someone else signed in. */
  reset() {
    this.visit++;
    this.all = {};
  }
}
export const online = new Online();
