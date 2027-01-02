// Titles people asked for. Everyone sees the open ones and can vote: one vote a person each, most wanted first.
import { api, type MediaRequest } from './api';
import { fresh, paths, peek } from './cache';
import { app } from './store.svelte';

class TitleRequests {
  private got = $state.raw<MediaRequest[] | null>(null);
  error = $state('');
  readonly all = $derived(this.got ?? peek<MediaRequest[]>(paths.requests) ?? null);
  readonly open = $derived(this.all?.filter((r) => r.status === 'open') ?? []);
  readonly closed = $derived(this.all?.filter((r) => r.status !== 'open') ?? []);

  async load() {
    try {
      const r = await fresh<MediaRequest[]>(paths.requests);
      if (r) this.got = r.data;
      this.error = '';
    } catch (e) {
      this.error = (e as Error).message;
    }
  }
  /** Shows at once. The order stays until the list is read again, so nothing jumps away under the finger. */
  async vote(id: string, title: string, on: boolean): Promise<boolean> {
    const was = this.got;
    const put = (f: (r: MediaRequest) => MediaRequest) => { if (this.all) this.got = this.all.map((r) => (r.id === id ? f(r) : r)); };
    put((r) => (r.mine === on ? r : { ...r, mine: on, votes: r.votes + (on ? 1 : -1) }));
    try {
      const now = await api.voteRequest(id, on);
      if (now) put(() => now);
      else {
        this.got = this.all?.filter((r) => r.id !== id) ?? null;
        app.notify(`Nobody wants “${title}” any more, so it’s off the list`);
      }
      return true;
    } catch (e) {
      this.got = was;
      app.notify((e as Error).message, 'error');
      void this.load();
      return false;
    }
  }
  /** Someone else signed in. */
  reset() {
    this.got = null;
    this.error = '';
  }
}
export const requests = new TitleRequests();
export const votesOf = (n: number) => (n === 1 ? '1 vote' : `${n} votes`);
