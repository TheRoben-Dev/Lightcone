// Notifications: what happened to you, what waits for your answer, and votes on what to remove.
import { api, del, get, post } from './api';
import { requests } from './requests.svelte';
import { app } from './store.svelte';
import type { Review } from './social.svelte';

export interface Notice {
  id: string;
  kind: 'like' | 'comment' | 'follow' | 'accepted' | 'guess' | 'reply' | 'mention' | 'award' | 'tagged' | 'helper' | 'listed' | 'listfollow' | 'joined' | 'upload' | 'ready' | 'declined' | 'poll' | 'pollnew' | 'pollsoon' | 'wish' | 'report' | 'fixed' | 'checkup';
  at: string;
  seen: boolean;
  about?: 'clip' | 'screenshot' | 'review' | 'scene' | 'comment' | null;
  /** Which award. */
  award?: string | null;
  /** Every award on it, the latest first. */
  gifts?: { kind: string; at: string; by: string }[] | null;
  /** The clip you were tagged in, while it waits for your answer. */
  asks?: string | null;
  /** About an open poll: whether you answered it. */
  voted?: boolean | null;
  /** Someone ran into a problem while watching. */
  report?: ReportInfo | null;
  title?: string | null;
  picture?: string | null;
  text?: string | null;
  url: string;
  people: Review['by'][];
  others: number;
}
/** What can be wrong with a movie or episode. The server knows the same names. */
export const PROBLEMS = [
  { id: 'sound', icon: 'audio', label: 'Bad or missing sound', said: 'reported a problem with the sound in' },
  { id: 'subtitles', icon: 'subtitles', label: 'Missing or wrong subtitles', said: 'reported a problem with the subtitles in' },
  { id: 'sync', icon: 'clock', label: 'Out of sync', said: 'reported sound or subtitles out of sync in' },
  { id: 'picture', icon: 'eye', label: 'Bad picture', said: 'reported a problem with the picture in' },
  { id: 'broken', icon: 'x', label: 'Won’t play or keeps stopping', said: 'couldn’t play' },
  { id: 'wrong', icon: 'film', label: 'Wrong movie or episode', said: 'got the wrong movie or episode in' },
  { id: 'other', icon: 'more', label: 'Something else', said: 'reported a problem in' },
] as const;
export type Problem = (typeof PROBLEMS)[number]['id'];
export interface ReportInfo {
  /** What the library check-up found in its file. */
  check?: { title: string; files: string[]; busy: boolean; at?: string | null; full: boolean; problems: string[] } | null;
  id: string; problem: Problem; /** What to play to see it; null when it's gone. */ play?: string | null;
  told: { name?: string | null; at: string; position?: number | null; note?: string | null; mode?: string | null; audio?: string | null; subtitle?: string | null; error?: string | null; device?: string | null }[];
}
export interface SpaceDisk { path: string; total: number; free: number; network: boolean; online: boolean; /** The library folders on it. */ folders: string[] }
export interface SpaceTitle {
  id: string; title: string; year?: number | null; kind: 'movie' | 'show'; size: number; episodes: number;
  people: number; midway: number; plays: number; last?: string | null; added?: string | null; removed: boolean;
  /** The library folders its files are in. */ folders?: string[] | null; votes?: number | null; itemId?: string | null; poster?: string | null;
}
export interface Poll {
  id: string; message?: string | null; asked: string; ends?: string | null; closed?: string | null; open: boolean;
  by: Review['by']; /** The titles you can do without; null before you answered. */ mine?: string[] | null;
  voted: number; voters: number; options: SpaceTitle[];
}
interface Got { items: Notice[]; unseen: number; follows: number; titles: number; /** Open requests to see and vote on; null when titles can't be asked for. */ wishes?: number | null; polls: number }

export const pollApi = {
  space: () => get<{ /** How far a library scan is, in percent; null when none runs. */ scanning?: number | null; titles: SpaceTitle[]; disks: SpaceDisk[] }>('/api/admin/space'),
  ask: (ids: string[], message: string, days: number) => post<Poll>('/api/admin/polls', { ids, message, days }),
  vote: (id: string, ids: string[]) => post<Poll>(`/api/polls/${id}/vote`, { ids }),
  extend: (id: string, days: number) => post<Poll>(`/api/admin/polls/${id}/extend`, { days }),
  close: (id: string) => post<Poll>(`/api/admin/polls/${id}/close`),
  drop: (id: string) => del(`/api/admin/polls/${id}`),
};

class Notices {
  got = $state.raw<Got | null>(null);
  polls = $state.raw<Poll[]>([]);
  /** The number on the bell. */
  readonly count = $derived(this.got ? this.got.unseen + this.got.follows : 0);
  /** An admin is picking titles to ask about. */
  asking = $state(false);
  private run = 0;

  async refresh(polls = app.here.name === 'ballot') {
    const run = ++this.run;
    try {
      const [got, list] = await Promise.all([get<Got>('/api/notices'), polls ? get<Poll[]>('/api/polls') : null]);
      if (run !== this.run) return;
      this.got = got;
      if (list) this.polls = list;
      // Just allowed to add media: the button should be there without a reload.
      if (app.account && !app.account.mayUpload && got.items.some((n) => n.kind === 'upload' && !n.seen)) app.account = await api.me();
    } catch {
      /* the number can wait */
    }
  }
  /** What is on the screen counts as seen; anything that comes in meanwhile doesn't. */
  async see() {
    const newest = this.got?.items[0]?.at;
    if (!newest || !this.got!.unseen) return;
    try {
      await post('/api/notices/seen', { until: newest });
      if (this.got) this.got = { ...this.got, unseen: 0 };
    } catch {
      /* next time */
    }
  }
  put(p: Poll) {
    this.polls = this.polls.some((x) => x.id === p.id) ? this.polls.map((x) => (x.id === p.id ? p : x)) : [p, ...this.polls];
    void this.refresh();
  }
  /** Someone else signed in. */
  reset() {
    this.run++;
    this.got = null;
    this.polls = [];
    this.asking = false;
    requests.reset();
  }
}
export const notices = new Notices();
