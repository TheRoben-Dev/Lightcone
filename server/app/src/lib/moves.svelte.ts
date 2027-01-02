// Moving titles, files and folders to another library folder, disk or NAS (admins).
import { get, post } from './api';
import { app } from './store.svelte';

export interface MoveJob {
  id: string; titleId?: string | null; title: string;
  state: 'queued' | 'copying' | 'away' | 'waiting' | 'settling' | 'removing' | 'done' | 'failed' | 'cancelled';
  size: number; files: number; done: number; /** Seconds. */ left?: number | null; from: string; to: string;
  error?: string | null; /** Something to know about one that is done. */ note?: string | null; ended?: string | null; mayCancel: boolean;
}
interface State { steppedAside: boolean; /** Jellyfin's scan that a move waits for. */ scan?: { what: 'earlier' | 'scan'; percent: number } | null; jobs: MoveJob[] }
export interface MoveTitle { id: string; name: string; kind: 'movie' | 'show'; from: string[]; size: number; files: number; /** Why it can't be moved. */ why?: string | null }
export interface MovePlace { kind: 'movie' | 'show'; path: string; free?: number | null; total?: number | null; network: boolean; writable: boolean }
export interface MovePlan { titles: MoveTitle[]; places: MovePlace[] }

export const isOpen = (j: MoveJob) => !['done', 'failed', 'cancelled'].includes(j.state);

class Moves {
  now = $state.raw<State | null>(null);
  readonly busy = $derived(!!this.now?.jobs.some(isOpen));

  private take(s: State) {
    const done = (x: State | null) => x?.jobs.filter((j) => j.state === 'done').map((j) => j.id) ?? [];
    const before = done(this.now);
    if (this.now && done(s).some((id) => !before.includes(id))) app.dirty++;
    this.now = s;
  }
  refresh = async () => this.take(await get<State>('/api/admin/moves'));
  plan = (titles: string[]) => post<MovePlan>('/api/admin/moves/plan', { titles });
  /** Returns what couldn't go along, in words. */
  start = async (titles: string[], to: { movie?: string; show?: string }) => {
    const r = await post<{ state: State; left: string[] }>('/api/admin/moves', { titles, to });
    this.take(r.state);
    return r.left;
  };
  planFile = (path: string, to: string) => post<{ no?: string | null; warn?: string | null }>('/api/admin/moves/files/plan', { path, to });
  startFile = async (path: string, to: string) => this.take((await post<{ state: State }>('/api/admin/moves/files', { path, to })).state);
  /** Without ids: all of them. */
  cancel = async (ids?: string[]) => this.take(await post<State>('/api/admin/moves/cancel', { ids: ids ?? null }));
  retry = async (id: string) => this.take(await post<State>('/api/admin/moves/retry', { ids: [id] }));
  clear = async () => this.take(await post<State>('/api/admin/moves/clear'));
}
export const moves = new Moves();
