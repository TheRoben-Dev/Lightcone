import { clock, locale, t } from './i18n.svelte';
// Shared game clips: their own list and their own endpoints, apart from the media library, and the
// queue for clips added in the browser (Savefile sends its clips straight to the server).
import { del, get, patch, post, put, deviceCaps } from './api';
import type { Given } from './awards.svelte';
import type { By, Named } from './social.svelte';

export interface Clip {
  id: string;
  /** A screenshot has a picture instead of a video. It lives in Social and on its owner's page, not under Clips. */
  kind: 'clip' | 'screenshot';
  url: string;
  title: string;
  /** False when the title is made up from the game's name. */
  named: boolean;
  game?: string | null;
  /** What was written with it. */
  description?: string | null;
  tags: string[];
  /** Only you see it. */
  private: boolean;
  /** You shared it, so you decide who sees it. */
  mine: boolean;
  captured: string;
  added: string;
  by: { id: string; name: string; username?: string | null; color: number; picture?: string | null };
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
  likes: number;
  liked: boolean;
  /** A few others who like it. */
  likers: string[];
  comments: number;
  /** The latest two comments, oldest first. */
  lately: ClipComment[];
  awards: Given[];
  /** Who was playing along. */
  with: By[];
  /** You were tagged: "asked" until you say whether it shows on your page too. */
  tagged?: 'asked' | 'shown' | 'quiet' | null;
  /** On your top shelf. */
  pinned: boolean;
  deleted?: string | null;
  goneAt?: string | null;
}
export interface ClipComment { id: string; /** What an award for it is given to. */ about: string; /** The comment it answers. */ to?: string | null; mentions: Named[]; awards: Given[]; text: string; at: string; by: { id: string; name: string; username?: string | null; color: number; picture?: string | null }; mine: boolean; canDelete: boolean }
export interface ClipList { enabled: boolean; mayShare: boolean; maxBytes: number; extensions: string[]; clips: Clip[] }
export interface ClipKey { id: string; app: string; device: string; account?: string | null; created: string; lastUsed?: string | null; sent: number; shots: number }
export interface ClipAdmin {
  enabled: boolean; folder?: string | null; maxBytes: number; online: boolean; free?: number | null; used: number; older: number; count: number; shots: number; deleted: number; systemDisk: boolean;
  suggestions: { path: string; free?: number | null; network: boolean }[];
}

export const clipsApi = {
  list: () => get<ClipList>('/api/clips'),
  one: (id: string) => get<Clip>(`/api/clips/${id}`),
  edit: (id: string, b: { title?: string; game?: { name: string }; description?: string; tags?: string[]; private?: boolean }) => patch<Clip>(`/api/clips/${id}`, b),
  remove: (id: string, forever = false) => del(`/api/clips/${id}${forever ? '?forever=true' : ''}`),
  restore: (id: string) => post<Clip>(`/api/clips/${id}/restore`),
  like: (id: string, on: boolean) => post<Clip>(`/api/clips/${id}/like`, { on }),
  comments: (id: string) => get<ClipComment[]>(`/api/clips/${id}/comments`),
  comment: (id: string, text: string, to?: string) => post<Clip>(`/api/clips/${id}/comments`, { text, to }),
  tag: (id: string, people: string[]) => put<Clip>(`/api/clips/${id}/with`, { people }),
  answerTag: (id: string, state: 'shown' | 'quiet' | 'off') => post<Clip>(`/api/clips/${id}/with/me`, { state }),
  uncomment: (id: string, comment: string) => del<Clip>(`/api/clips/${id}/comments/${comment}`),
  batch: (ids: string[], action: 'delete' | 'restore' | 'private' | 'public' | 'game', game?: string) => post<{ done: string[]; skipped: number; problem?: string | null }>('/api/clips/batch', { ids, action, game }),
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
  if (own) return `/api/clips/${c.id}/video?v=${c.size}`;
  return c.copy ? `/api/clips/${c.id}/video?copy=true` : null;
}

export const fold = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** Picks the clips without a game. */
export const NO_GAME = '\u0000';

/** What's picked on the Clips page. Kept here so the clip player's next and previous follow the same list. */
const recall = (k: string) => { try { return localStorage.getItem('lc.clips.' + k); } catch { return null; } };
class ClipView {
  all = $state<Clip[] | null>(null);
  info = $state<Omit<ClipList, 'clips'> | null>(null);
  game = $state('');
  by = $state('');
  seen = $state<'' | 'public' | 'private'>('');
  q = $state('');
  sort = $state<'added' | 'captured' | 'longest'>('added');

  /** Clips that arrived while the feed was being read; they wait for a tap so nothing jumps. */
  waiting = $state(0);
  /** The feed's sound is off until asked for, and then on for every clip. */
  quiet = $state(true);
  /** How many were drawn, for coming back to the same place. */
  drawn = 0;
  autoplay = $state(recall('autoplay') !== '0');
  setAutoplay(on: boolean) {
    this.autoplay = on;
    try { localStorage.setItem('lc.clips.autoplay', on ? '1' : '0'); } catch { /* private mode */ }
  }

  /** `hold`: clips that aren't on the page yet are only counted. */
  async load(hold = false) {
    const { clips, ...info } = await clipsApi.list();
    const known = new Set(this.all?.map((c) => c.id));
    this.waiting = hold && this.all ? clips.filter((c) => !known.has(c.id)).length : 0;
    this.all = this.waiting ? clips.filter((c) => known.has(c.id)) : clips;
    this.info = info;
  }

  put(c: Clip) {
    if (this.all) this.all = this.all.map((x) => (x.id === c.id ? c : x));
  }

  get shown(): Clip[] {
    const words = fold(this.q).split(/\s+/).filter(Boolean);
    const list = (this.all ?? []).filter(
      (c) =>
        (!this.game || (c.game ?? NO_GAME) === this.game) &&
        (!this.seen || c.private === (this.seen === 'private')) &&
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

export interface ClipSend { key: string; file: File; title: string; game: string; hide: boolean; sent: number; state: 'queued' | 'sending' | 'failed'; error?: string; id?: string }

class ClipQueue {
  list = $state<ClipSend[]>([]);
  private running = false;

  add(items: { file: File; title: string; game: string; hide: boolean }[]) {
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
        private: s.hide,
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

/** Its title, or for a clip without one the game and when it was recorded, so two of the same game differ. */
export function nameOf(c: Clip): string {
  if (c.named) return c.title;
  const d = new Date(c.captured), now = new Date();
  const day = d.toLocaleDateString(locale(), { day: 'numeric', month: 'short', year: d.getFullYear() === now.getFullYear() ? undefined : 'numeric' });
  return `${c.game ?? t(isShot(c) ? 'Screenshot' : 'Clip')} · ${day}, ${clock(d)}`;
}
export const isShot = (c: Clip) => c.kind === 'screenshot';
/** What it says under it: its title, else the caption, else the game and the time. */
export const lineOf = (c: Clip) => (c.named ? c.title : c.description || nameOf(c));
/** "3 clips · 1 screenshot" */
export const countOf = (clips: number, shots: number) => [clips || !shots ? t(clips === 1 ? '1 clip' : `${clips} clips`) : '', shots ? t(shots === 1 ? '1 screenshot' : `${shots} screenshots`) : ''].filter(Boolean).join(' · ');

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
