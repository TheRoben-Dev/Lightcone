// The space saver: smaller copies of movies and shows in place of the originals (admins).
import { get, post } from './api';
import { app } from './store.svelte';

export type Target = 'same' | '1080' | '720';
export interface ShrinkJob {
  id: string; titleId: string; title: string; part?: string | null; target: Target;
  state: 'queued' | 'converting' | 'checking' | 'waiting' | 'swapping' | 'done' | 'skipped' | 'failed' | 'cancelled';
  before: number; expected: number; after?: number | null; error?: string | null; ended?: string | null;
  progress?: number | null; /** Seconds. */ left?: number | null;
}
interface State { paused: boolean; steppedAside: boolean; slow: boolean; freed: number; left?: number | null; jobs: ShrinkJob[] }
export interface ShrinkSum {
  season?: number | null; files: number; size: number; linked: number; hdr: number; sound: number;
  options: Record<Target, { size: number; files: number; left: { why: string; files: number }[] }>;
}
export interface ShrinkTitle { id: string; name: string; kind: 'movie' | 'show'; seasons?: ShrinkSum[] | null; all: ShrinkSum }
export interface ShrinkPick { id: string; seasons?: number[] }

export const isOpen = (j: ShrinkJob) => !['done', 'skipped', 'failed', 'cancelled'].includes(j.state);

class Shrink {
  now = $state.raw<State | null>(null);
  readonly busy = $derived(!!this.now?.jobs.some(isOpen));

  private take(s: State) {
    const done = (x: State | null) => x?.jobs.filter((j) => j.state === 'done').length ?? 0;
    // The library's own numbers (4K, file size) come along.
    if (this.now && done(s) > done(this.now)) app.dirty++;
    this.now = s;
  }
  refresh = async () => this.take(await get<State>('/api/admin/shrink'));
  plan = (titles: ShrinkPick[]) => post<{ titles: ShrinkTitle[] }>('/api/admin/shrink/plan', { titles });
  start = async (titles: ShrinkPick[], target: Target, password: string) => this.take(await post<State>('/api/admin/shrink', { titles, target, password }));
  pause = async (on: boolean) => this.take(await post<State>(`/api/admin/shrink/${on ? 'pause' : 'resume'}`));
  /** Without ids: all of them. */
  cancel = async (ids?: string[]) => this.take(await post<State>('/api/admin/shrink/cancel', { ids: ids ?? null }));
  clear = async () => this.take(await post<State>('/api/admin/shrink/clear'));
}
export const shrink = new Shrink();

/** "2 h 5 min", "12 min", "1 min". */
export function span(seconds: number): string {
  const m = Math.max(1, Math.round(seconds / 60));
  return m >= 60 ? `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}` : `${m} min`;
}
