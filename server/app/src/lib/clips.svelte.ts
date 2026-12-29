import { locale } from './i18n.svelte';
// Shared game clips: their own list and their own endpoints, apart from the media library, and the
// queue for clips added in the browser (Savefile sends its clips straight to the server).
import { del, get, patch, post, put, deviceCaps } from './api';

export interface Clip {
  id: string;
  url: string;
  title: string;
  /** False when the title is made up from the game's name. */
  named: boolean;
  game?: string | null;
  description?: string | null;
  tags: string[];
  captured: string;
  added: string;
  by: { id: string; name: string; color: number };
  via?: string | null;
  size: number;
  duration: number;
  width: number;
  height: number;
  fps: number;
  codec: string;
  state: 'processing' | 'ready' | 'failed';
  error?: string | null;
  progress?: number | null;
  original: 'all' | 'some' | 'none';
  copy: boolean;
  thumb: boolean;
  fileName: string;
  canEdit: boolean;
  deleted?: string | null;
  goneAt?: string | null;
}
export interface ClipList { enabled: boolean; mayShare: boolean; maxBytes: number; extensions: string[]; clips: Clip[] }
export interface ClipKey { id: string; app: string; device: string; account?: string | null; created: string; lastUsed?: string | null; sent: number }
export interface ClipAdmin {
  enabled: boolean; folder?: string | null; maxBytes: number; online: boolean; free?: number | null; used: number; count: number; deleted: number; systemDisk: boolean;
  suggestions: { path: string; free?: number | null; network: boolean }[];
}

export const clipsApi = {
  list: () => get<ClipList>('/api/clips'),
  one: (id: string) => get<Clip>(`/api/clips/${id}`),
  edit: (id: string, b: { title?: string; game?: { name: string }; description?: string; tags?: string[] }) => patch<Clip>(`/api/clips/${id}`, b),
  remove: (id: string, forever = false) => del(`/api/clips/${id}${forever ? '?forever=true' : ''}`),
  restore: (id: string) => post<Clip>(`/api/clips/${id}/restore`),
  deleted: () => get<Clip[]>('/api/clips/deleted'),
  code: () => post<{ code: string; minutes: number }>('/api/clips/code'),
  keys: () => get<ClipKey[]>('/api/clips/keys'),
  revoke: (id: string) => del(`/api/clips/keys/${id}`),
  admin: () => get<ClipAdmin>('/api/admin/clips'),
  save: (b: { enabled: boolean; folder?: string | null; maxBytes?: number }) => put<ClipAdmin>('/api/admin/clips', b),
};

/** The version this device plays: the original when it can, else the copy that plays everywhere; null while neither is there. */
export function sourceOf(c: Clip): string | null {
  const caps = deviceCaps();
  const own = c.original === 'all' || (c.original === 'some' && ((c.codec === 'hevc' && caps.hevc) || (c.codec === 'av1' && caps.av1)));
  if (own) return `/api/clips/${c.id}/video`;
  return c.copy ? `/api/clips/${c.id}/video?copy=true` : null;
}

export const fold = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** What's picked on the Clips page. Kept here so the clip player's next and previous follow the same list. */
class ClipView {
  all = $state<Clip[] | null>(null);
  info = $state<Omit<ClipList, 'clips'> | null>(null);
  game = $state('');
  by = $state('');
  q = $state('');
  sort = $state<'added' | 'captured' | 'longest'>('added');

  async load() {
    const { clips, ...info } = await clipsApi.list();
    this.all = clips;
    this.info = info;
  }

  put(c: Clip) {
    if (this.all) this.all = this.all.map((x) => (x.id === c.id ? c : x));
  }

  get shown(): Clip[] {
    const words = fold(this.q).split(/\s+/).filter(Boolean);
    const list = (this.all ?? []).filter(
      (c) =>
        (!this.game || c.game === this.game) &&
        (!this.by || c.by.id === this.by) &&
        (words.length === 0 || ((hay) => words.every((w) => hay.includes(w)))(fold([c.title, c.game, c.description, c.by.name, ...c.tags].filter(Boolean).join(' ')))),
    );
    if (this.sort === 'captured') return list.sort((a, b) => b.captured.localeCompare(a.captured));
    if (this.sort === 'longest') return list.sort((a, b) => b.duration - a.duration);
    return list;
  }

  /** Games and people that have clips, most clips first. */
  get games() {
    return count((this.all ?? []).filter((c) => c.game).map((c) => [c.game!, c.game!]));
  }
  get people() {
    return count((this.all ?? []).map((c) => [c.by.id, c.by.name]));
  }
}

function count(pairs: [string, string][]) {
  const m = new Map<string, { id: string; name: string; n: number }>();
  for (const [id, name] of pairs) {
    const e = m.get(id) ?? { id, name, n: 0 };
    e.n++;
    m.set(id, e);
  }
  return [...m.values()].sort((a, b) => b.n - a.n || a.name.localeCompare(b.name));
}

export const clipView = new ClipView();

// ---------------- adding clips in the browser ----------------

export interface ClipSend { key: string; file: File; title: string; game: string; sent: number; state: 'queued' | 'sending' | 'failed'; error?: string; id?: string }

class ClipQueue {
  list = $state<ClipSend[]>([]);
  private running = false;

  add(items: { file: File; title: string; game: string }[]) {
    for (const i of items) {
      const key = `web:${i.file.name}|${i.file.size}|${i.file.lastModified}`;
      if (this.list.some((x) => x.key === key && x.state !== 'failed')) continue;
      this.list = [...this.list.filter((x) => x.key !== key), { ...i, key, sent: 0, state: 'queued' }];
    }
    this.pump();
  }

  retry(s: ClipSend) {
    s.state = 'queued';
    s.error = undefined;
    this.pump();
  }

  cancel(s: ClipSend) {
    this.list = this.list.filter((x) => x.key !== s.key);
    if (s.id) del(`/api/clips/uploads/${s.id}`).catch(() => {});
  }

  private async pump() {
    if (this.running) return;
    this.running = true;
    let next: ClipSend | undefined;
    while ((next = this.list.find((x) => x.state === 'queued'))) await this.send(next);
    this.running = false;
  }

  private async send(s: ClipSend) {
    const here = () => this.list.some((x) => x.key === s.key);
    s.state = 'sending';
    try {
      // The server finds an unfinished upload of the same file by its clientId, also after a reload.
      const start = await post<{ id: string; offset: number; chunkBytes: number; clip?: Clip }>('/api/clips/uploads', {
        clientId: s.key,
        fileName: s.file.name,
        size: s.file.size,
        title: s.title.trim() || null,
        game: s.game.trim() ? { name: s.game.trim() } : null,
        capturedAt: new Date(s.file.lastModified).toISOString(),
      });
      s.id = start.id;
      s.sent = start.offset ?? 0;
      let clip = start.clip;
      let tries = 0;
      while (!clip) {
        if (!here()) return;
        try {
          const res = await fetch(`/api/clips/uploads/${s.id}?offset=${s.sent}`, {
            method: 'PATCH',
            credentials: 'same-origin',
            headers: { 'content-type': 'application/octet-stream' },
            body: s.file.slice(s.sent, s.sent + start.chunkBytes),
          });
          const data = await res.json().catch(() => ({}));
          if (!res.ok) throw Object.assign(new Error(data.error || `The server said ${res.status}.`), { fatal: res.status >= 400 && res.status < 500 });
          s.sent = data.offset;
          clip = data.clip ?? undefined;
          tries = 0;
        } catch (e) {
          if ((e as { fatal?: boolean }).fatal || ++tries > 6) throw e;
          await new Promise((r) => setTimeout(r, Math.min(30000, 1000 * 2 ** tries)));
        }
      }
      this.list = this.list.filter((x) => x.key !== s.key);
      await clipView.load().catch(() => {});
    } catch (e) {
      s.state = 'failed';
      s.error = (e as Error).message;
    }
  }
}

export const clipQueue = new ClipQueue();

export function ago(iso: string): string {
  const d = new Date(iso);
  const mins = Math.round((Date.now() - d.getTime()) / 60000);
  if (mins < 1) return 'just now';
  if (mins < 60) return `${mins} min ago`;
  if (mins < 24 * 60) return `${Math.floor(mins / 60)} h ago`;
  if (mins < 7 * 24 * 60) return `${Math.floor(mins / 1440)} d ago`;
  return d.toLocaleDateString(locale(), { day: 'numeric', month: 'short', year: d.getFullYear() === new Date().getFullYear() ? undefined : 'numeric' });
}

/** Works on plain http too, where the Clipboard API is missing. */
export async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const t = document.createElement('textarea');
    t.value = text;
    t.style.cssText = 'position:fixed;opacity:0';
    document.body.appendChild(t);
    t.select();
    let ok = false;
    try {
      ok = document.execCommand('copy');
    } catch {
      ok = false;
    }
    t.remove();
    return ok;
  }
}
