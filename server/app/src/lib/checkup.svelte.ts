// The library check-up (admins): files that don't play, sound and subtitles that are missing. It only reports.
import { get, post } from './api';

export type CheckGroup = 'file' | 'sound' | 'subs';
export interface CheckRow {
  /** Jellyfin's id of the movie or show. */
  id: string; title: string; year?: number | null; kind: 'movie' | 'show'; group: CheckGroup; hidden: boolean;
  /** Its page in Lightcone. */
  itemId?: string | null; poster?: string | null; files: number;
  /** When all its files have the same problem. */
  text?: string | null;
  items: { id: string; part?: string | null; file: string; text: string; at?: string | null }[];
}
export interface CheckAsk { id: string; title: string; full: boolean; state: 'queued' | 'checking' | 'done' | 'cancelled'; done: number; bad: number; files: number; at: string }
interface State {
  enabled: boolean; languages: string[]; known: { id: string; name: string }[]; /** The movie database is connected. */ database: boolean;
  ready: boolean; total: number; seen: number; waiting?: string | null; away: string[];
  now?: { title: string; part?: string | null; full: boolean; progress: number } | null;
  asks: CheckAsk[]; rows?: CheckRow[] | null;
}

class CheckUp {
  now = $state.raw<State | null>(null);
  rows = $state.raw<CheckRow[] | null>(null);
  readonly busy = $derived(!!this.now && (!!this.now.now || this.now.asks.some((a) => a.state !== 'done' && a.state !== 'cancelled') || this.now.seen < this.now.total));
  private told = '';
  private last = 0;

  private take(s: State) {
    this.now = s;
    if (s.rows) {
      this.rows = s.ready ? s.rows : null;
      this.told = this.mark(s);
      this.last = Date.now();
    }
  }
  /** What has been looked at: while this stays the same, so does the list. */
  private mark = (s: State) => `${s.ready} ${s.total} ${s.seen} ${s.asks.map((a) => a.done).join()}`;

  load = async () => this.take(await get<State>('/api/admin/checkup'));
  /** The progress, and the whole list only when there may be something new in it. */
  refresh = async () => {
    const s = await get<State>('/api/admin/checkup?rows=false');
    if (this.mark(s) !== this.told && Date.now() - this.last > 5000) return this.load();
    this.take(s);
  };
  set = async (b: { enabled?: boolean; languages?: string[] }) => this.take(await post<State>('/api/admin/checkup', b));
  look = async () => this.take(await post<State>('/api/admin/checkup/look'));
  ask = async (title: string, b: { files?: string[]; group?: CheckGroup; full?: boolean } = {}) => this.take(await post<State>('/api/admin/checkup/ask', { title, ...b }));
  drop = async (id: string) => this.take(await post<State>('/api/admin/checkup/drop', { id }));
  hide = async (title: string, group: CheckGroup, on: boolean) => this.take(await post<State>('/api/admin/checkup/hide', { title, group, on }));
}
export const checkup = new CheckUp();
