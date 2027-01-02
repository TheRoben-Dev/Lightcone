// Resumable uploads, written straight to the drive of the library folder picked for each file. The queue lives here (not on the page), so files keep
// going while you browse. Each file goes up in chunks; a dropped connection retries, and choosing
// the same file again after a reload continues where the server stopped.
import { del, get, post } from './api';

export type UploadKind = 'auto' | 'movie' | 'episode';
export type LibraryType = 'movies' | 'tvshows';

/** What the files are and which library folder each type goes to, as chosen when they were added. */
export interface UploadTarget {
  kind: UploadKind;
  movies?: string | null;
  tvshows?: string | null;
}

/** The one place uploads go, set by an admin under Settings, Storage. */
export interface UploadHome {
  folder: string; movies: string; shows: string;
  state: 'ok' | 'offline' | 'gone' | 'readonly'; text?: string | null;
  canMovies: boolean; canShows: boolean;
  free?: number | null; total?: number | null; network: boolean; systemDisk: boolean;
}

export type UploadState = 'queued' | 'uploading' | 'paused' | 'done' | 'failed';

export interface Upload {
  key: string;
  file: File;
  name: string;
  size: number;
  sent: number;
  state: UploadState;
  error?: string;
  id?: string;
  rate: number;
  target: UploadTarget;
  /** Where the server put it, once it started: library type and folder. */
  type?: LibraryType;
  library?: string;
}

const KEY = 'lc-uploads';
const memo = (): Record<string, string> => {
  try {
    return JSON.parse(localStorage.getItem(KEY) ?? '{}');
  } catch {
    return {};
  }
};
const remember = (key: string, id: string | null) => {
  try {
    const m = memo();
    if (id) m[key] = id;
    else delete m[key];
    localStorage.setItem(KEY, JSON.stringify(m));
  } catch {
    /* private mode: no resume after a reload, uploads still work */
  }
};

/** Uploading files from a folder keeps the folder name, so "Show/Season 1/01.mkv" can be sorted. */
const nameOf = (f: File) => (f as File & { webkitRelativePath?: string }).webkitRelativePath || f.name;

class Uploads {
  list = $state<Upload[]>([]);
  private running = false;

  get active() {
    return this.list.filter((u) => u.state === 'queued' || u.state === 'uploading');
  }

  add(files: FileList | File[], target: UploadTarget = { kind: 'auto' }) {
    for (const file of Array.from(files)) {
      if (file.size === 0) continue;
      const key = `${nameOf(file)}|${file.size}|${file.lastModified}`;
      if (this.list.some((u) => u.key === key && u.state !== 'failed' && u.state !== 'done')) continue;
      this.list = [...this.list.filter((u) => u.key !== key), { key, file, name: nameOf(file), size: file.size, sent: 0, state: 'queued', rate: 0, target: { ...target } }];
    }
    this.pump();
  }

  /** A file that never got started (say, not enough room) can try again with a different destination. */
  retry(u: Upload, target?: UploadTarget) {
    if (target && !u.id) u.target = { ...target };
    u.state = 'queued';
    u.error = undefined;
    this.pump();
  }

  async cancel(u: Upload) {
    const wasRunning = u.state === 'uploading';
    u.state = 'failed';
    u.error = 'Cancelled';
    if (u.id) {
      remember(u.key, null);
      if (!wasRunning) await del(`/api/media/uploads/${u.id}`).catch(() => {});
    }
    this.list = this.list.filter((x) => x !== u);
  }

  clearDone() {
    this.list = this.list.filter((u) => u.state !== 'done');
  }

  private async pump() {
    if (this.running) return;
    this.running = true;
    try {
      let next: Upload | undefined;
      while ((next = this.list.find((u) => u.state === 'queued'))) {
        await this.send(next);
      }
    } finally {
      this.running = false;
    }
  }

  private async send(u: Upload) {
    u.state = 'uploading';
    try {
      let chunk = 16 * 1024 * 1024;
      const known = memo()[u.key];
      if (known) {
        try {
          const r = await get<{ id: string; offset: number; type?: LibraryType; library?: string }>(`/api/media/uploads/${known}`);
          u.id = r.id;
          u.sent = r.offset;
          u.type = r.type;
          u.library = r.library;
        } catch {
          remember(u.key, null);
        }
      }
      if (!u.id) {
        const t = u.target;
        const r = await post<{ id: string; offset: number; chunk: number; type?: LibraryType; library?: string }>('/api/media/uploads', {
          name: u.name,
          size: u.size,
          kind: t.kind,
          movies: t.movies ?? null,
          shows: t.tvshows ?? null,
        });
        u.id = r.id;
        u.type = r.type;
        u.library = r.library;
        u.sent = r.offset;
        chunk = r.chunk || chunk;
        remember(u.key, r.id);
      }
      let tries = 0;
      while (u.sent < u.size) {
        if (this.list.indexOf(u) < 0 || u.state !== 'uploading') return;   // cancelled
        const end = Math.min(u.size, u.sent + chunk);
        const started = performance.now();
        try {
          const res = await fetch(`/api/media/uploads/${u.id}?offset=${u.sent}`, {
            method: 'PATCH',
            credentials: 'same-origin',
            headers: { 'content-type': 'application/octet-stream' },
            body: u.file.slice(u.sent, end),
          });
          const data = await res.json().catch(() => ({}));
          if (res.status === 409 && typeof data.offset === 'number') {
            u.sent = data.offset;   // the server has a different amount; carry on from there
            continue;
          }
          if (!res.ok) throw new Error(data.error || `The server said ${res.status}.`);
          const secs = Math.max(0.05, (performance.now() - started) / 1000);
          const rate = (end - u.sent) / secs;
          u.rate = u.rate ? u.rate * 0.7 + rate * 0.3 : rate;
          u.sent = data.offset ?? end;
          tries = 0;
        } catch (e) {
          if (++tries > 6) throw e;
          await new Promise((r) => setTimeout(r, Math.min(30000, 1000 * 2 ** tries)));
        }
      }
      u.state = 'done';
      remember(u.key, null);
    } catch (e) {
      u.state = 'failed';
      u.error = (e as Error).message;
    }
  }
}

export const uploads = new Uploads();

export function fmtBytes(n: number): string {
  if (n >= 1e12) return `${(n / 1e12).toFixed(1)} TB`;
  if (n >= 1e9) return `${(n / 1e9).toFixed(1)} GB`;
  if (n >= 1e6) return `${(n / 1e6).toFixed(0)} MB`;
  return `${Math.max(1, Math.round(n / 1e3))} KB`;
}
