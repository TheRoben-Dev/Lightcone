// GIFs from KLIPY, once an admin has added a key (Settings › Server). As its rules ask, this page talks to it
// directly and nothing is kept on the way. It gets to know what is searched for, and a made-up number per visit
// in place of who you are.
import { get } from './api';
import { locale } from './i18n.svelte';

export interface Gif { url: string; w: number; h: number; title?: string | null }
export interface Found { slug: string; title: string; blur: string; small: Gif; full: Gif }
interface Pic { url: string; width: number; height: number }
interface Raw { slug: string; title?: string; type: string; blur_preview?: string; file?: Partial<Record<'hd' | 'md' | 'sm' | 'xs', Partial<Record<'webp' | 'gif', Pic>>>> }

const visitor = Array.from(crypto.getRandomValues(new Uint8Array(12)), (b) => b.toString(16).padStart(2, '0')).join('');
const api = (key: string, path: string) => `https://api.klipy.com/api/v1/${encodeURIComponent(key)}/gifs/${path}`;
const from = (r: Raw, ...sizes: ('hd' | 'md' | 'sm' | 'xs')[]): Gif | null => {
  for (const s of sizes) {
    const p = r.file?.[s]?.webp ?? r.file?.[s]?.gif;
    if (p?.url) return { url: p.url, w: p.width, h: p.height, title: r.title };
  }
  return null;
};

async function ask(key: string, q: string, page: number, count: number, signal?: AbortSignal): Promise<{ list: Found[]; more: boolean }> {
  const query = new URLSearchParams({ page: String(page), per_page: String(count), customer_id: visitor, content_filter: 'medium', format_filter: 'webp,gif', locale: locale()?.startsWith('sv') ? 'sv_SE' : 'en_US' });
  if (q) query.set('q', q);
  let res: Response;
  try {
    res = await fetch(`${api(key, q ? 'search' : 'trending')}?${query}`, { signal, credentials: 'omit', referrerPolicy: 'no-referrer' });
  } catch (e) {
    if ((e as Error).name === 'AbortError') throw e;
    throw new Error('KLIPY can’t be reached from this browser.');
  }
  if (res.status === 429) throw new Error('No more GIF searches this hour.');
  const body = (await res.json().catch(() => null)) as { result?: boolean; data?: { data?: Raw[]; has_next?: boolean } } | null;
  if (!res.ok || !body?.result) throw new Error('KLIPY doesn’t accept this key.');
  const list = (body.data?.data ?? []).flatMap((r) => {
    const small = from(r, 'sm', 'xs', 'md'), full = from(r, 'md', 'sm', 'hd');
    return r.type === 'gif' && small && full ? [{ slug: r.slug, title: r.title ?? '', blur: r.blur_preview ?? '', small, full }] : [];
  });
  return { list, more: !!body.data?.has_next };
}

class Gifs {
  key = $state<string | null | undefined>();
  async load() {
    try {
      this.key = (await get<{ key: string | null }>('/api/gifs')).key;
    } catch {
      /* next time */
    }
  }
  /** What people like now when there is nothing to search for. */
  find = (q: string, page: number, signal?: AbortSignal) => ask(this.key ?? '', q, page, 24, signal);
  /** Throws with what is wrong. */
  test = (key: string) => ask(key, '', 1, 8);
  /** KLIPY counts what gets sent, for better results. */
  sent(g: Found, q: string) {
    void fetch(api(this.key ?? '', `share/${encodeURIComponent(g.slug)}`), { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ customer_id: visitor, q }), credentials: 'omit', referrerPolicy: 'no-referrer' }).catch(() => {});
  }
}
export const gifs = new Gifs();
