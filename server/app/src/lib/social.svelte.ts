// The Social tab: people, their pages, and a feed of what you and the people you follow shared. Nobody
// is ever suggested; people are found by typing their name.
import { del, get, post, put, type Item, type Ticket } from './api';
import { fresh, peek } from './cache';
import { clipView, clipsApi, type Clip, type ClipComment } from './clips.svelte';
import { app } from './store.svelte';

export interface By { id: string; name: string; username?: string | null; color: number; picture?: string | null }
export interface Person extends By {
  username: string;
  private: boolean;
  me: boolean;
  /** "asked" waits for their yes: their page is private. */
  follows: 'yes' | 'asked' | 'no';
  followsYou: boolean;
}
export interface Review {
  id: string;
  kind: 'movie' | 'show';
  title: string;
  year?: number | null;
  stars: number;
  text?: string | null;
  shared: boolean;
  genre?: string | null;
  added: string;
  edited?: string | null;
  mine: boolean;
  /** It gives something away. */
  spoiler: boolean;
  /** And you haven't watched the title. */
  cover: boolean;
  by: By;
  poster?: string | null;
  ticket?: Ticket | null;
  /** The title in your own library. */
  item?: Item | null;
  /** Where its page is, if it has one here. */
  page?: string | null;
  likes: number;
  liked: boolean;
  likers: string[];
  comments: number;
  lately: ClipComment[];
}
export type Post = { type: 'clip'; clip: Clip } | { type: 'review'; review: Review };
export interface Favorite { itemId: string; title: string; year?: number | null; poster?: string | null; page?: string | null }
export interface Page { person: Person; bio: string; banner?: string | null; open: boolean; followers: number; following: number; clips?: number | null; reviews?: number | null; favorites?: Favorite[] | null }
export interface MyPage { bio: string; private: boolean; hideDates: boolean; picture?: string | null; banner?: string | null; favorites: Favorite[]; savefile: boolean }
export interface Summary { requests: Person[]; loved: Review[]; following: number; savefile: boolean }
export interface Follows { following: Person[]; followers: Person[]; asked: Person[] }
/** What the people you follow made of one title. */
export interface About { stars?: number | null; rated: number; reviews: Review[] }
type Saved = { ticket: Ticket | null; review: Review | null };

async function picture(path: string, file: Blob): Promise<MyPage> {
  const res = await fetch(path, { method: 'PUT', credentials: 'same-origin', headers: { 'content-type': file.type || 'image/jpeg' }, body: file });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.error ?? `The server said ${res.status}.`);
  return data;
}

export const socialApi = {
  find: (q: string) => get<Person[]>(`/api/social/people?q=${encodeURIComponent(q)}`),
  follow: (id: string, on: boolean) => post<Person>(`/api/social/people/${id}/follow`, { on }),
  answer: (id: string, accept: boolean) => post<Person>(`/api/social/requests/${id}`, { accept }),
  unfollower: (id: string) => del(`/api/social/followers/${id}`),
  saveMe: (b: { bio?: string; private?: boolean; hideDates?: boolean; favorites?: string[]; savefile?: boolean }) => put<MyPage>('/api/social/me', b),
  setPicture: (f: Blob) => picture('/api/social/me/picture', f),
  setBanner: (f: Blob) => picture('/api/social/me/banner', f),
  dropPicture: () => del<MyPage>('/api/social/me/picture'),
  dropBanner: () => del<MyPage>('/api/social/me/banner'),
  review: (id: string) => get<Review>(`/api/social/reviews/${id}`),
  /** What was written about a title before, and its ticket. */
  before: (id: string, number?: number) => get<Saved>(`/api/social/review?id=${encodeURIComponent(id)}${number ? `&number=${number}` : ''}`),
  save: (b: { itemId: string; number?: number; stars: number; text: string; share: boolean; spoiler: boolean }) => post<Saved>('/api/social/reviews', b),
  remove: (id: string) => del(`/api/social/reviews/${id}`),
  send: (b: { to: string[]; itemId: string; note: string }) => post<{ sent: number }>('/api/social/send', b),
};

export const socialPaths = {
  summary: '/api/social',
  me: '/api/social/me',
  follows: '/api/social/follows',
  page: (username: string) => `/api/social/people/${encodeURIComponent(username)}`,
  about: (i: Item) => `/api/social/about?id=${encodeURIComponent(i.id)}&kind=${i.kind}&title=${encodeURIComponent(i.title)}${i.year ? `&year=${i.year}` : ''}`,
  feed: (kind: string, who = '', before = '') => `/api/social/feed?kind=${kind}${who ? `&who=${who}` : ''}${before ? `&before=${encodeURIComponent(before)}` : ''}`,
};
export const pagePath = (username: string) => `/u/${encodeURIComponent(username)}`;
/** Opens someone's page. Someone who was removed has none. */
export function openPerson(p: { username?: string | null }) {
  if (p.username) app.navigate(pagePath(p.username));
}

// ---------------- likes and comments, the same under a clip and a review ----------------

export type Talked = Clip | Review;
export const isReview = (x: Talked): x is Review => 'stars' in x;
const at = (id: string) => `/api/social/reviews/${id}`;
export const talk = {
  like: (x: Talked, on: boolean): Promise<Talked> => (isReview(x) ? post<Review>(`${at(x.id)}/like`, { on }) : clipsApi.like(x.id, on)),
  comments: (x: Talked) => (isReview(x) ? get<ClipComment[]>(`${at(x.id)}/comments`) : clipsApi.comments(x.id)),
  say: (x: Talked, text: string): Promise<Talked> => (isReview(x) ? post<Review>(`${at(x.id)}/comments`, { text }) : clipsApi.comment(x.id, text)),
  unsay: (x: Talked, comment: string): Promise<Talked> => (isReview(x) ? del<Review>(`${at(x.id)}/comments/${comment}`) : clipsApi.uncomment(x.id, comment)),
  /** Everywhere this clip or review shows. */
  put(x: Talked) {
    if (!isReview(x)) clipView.put(x);
    social.put(x);
  },
};

// ---------------- the feed ----------------

interface Part { posts: Post[]; next: string | null }
export const postId = (p: Post) => (p.type === 'clip' ? p.clip.id : p.review.id);

class Social {
  /** By what it shows: "" or "clips" or "reviews", and for one person's page their id. */
  lists = $state.raw<Record<string, Part>>({});
  info = $state.raw<Summary | null>(null);
  /** New posts that came while the feed was being read; they wait for a tap so nothing jumps. */
  waiting = $state(0);
  kind = $state<'' | 'clips' | 'reviews'>('');
  /** Spoilers you chose to read. */
  private read = $state.raw<string[]>([]);
  covered = (r: Review) => r.cover && !this.read.includes(r.id);
  uncover = (id: string) => (this.read = [...this.read, id]);

  key = (kind: string, who = '') => `${kind}|${who}`;
  list(kind: string, who = ''): Part | undefined {
    return this.lists[this.key(kind, who)] ?? peek<Part>(socialPaths.feed(kind, who));
  }

  async load(kind: string, who = '', hold = false) {
    const got = await fresh<Part>(socialPaths.feed(kind, who));
    if (!got) return;
    const k = this.key(kind, who), was = this.lists[k], first = got.data;
    const known = new Set(was?.posts.map(postId));
    const news = first.posts.filter((p) => !known.has(postId(p))).length;
    if (hold && was && news) {
      this.waiting = news;
      for (const p of first.posts) if (known.has(postId(p))) this.put(p.type === 'clip' ? p.clip : p.review);
      return;
    }
    if (!who) this.waiting = 0;
    // What was read further down stays, as long as it joins up with the first part.
    const last = first.posts.at(-1), i = last && was ? was.posts.findIndex((p) => postId(p) === postId(last)) : -1;
    const tail = i >= 0 && was!.posts.length > i + 1;
    this.lists = { ...this.lists, [k]: tail ? { posts: [...first.posts, ...was!.posts.slice(i + 1)], next: was!.next } : first };
  }
  private busy = new Set<string>();
  async more(kind: string, who = '') {
    const k = this.key(kind, who), now = this.list(kind, who);
    if (!now?.next || this.busy.has(k)) return;
    this.busy.add(k);
    try {
      const part = await get<Part>(socialPaths.feed(kind, who, now.next));
      const was = this.list(kind, who)!;
      const known = new Set(was.posts.map(postId));
      this.lists = { ...this.lists, [k]: { posts: [...was.posts, ...part.posts.filter((p) => !known.has(postId(p)))], next: part.next } };
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      this.busy.delete(k);
    }
  }

  private each(f: (p: Post) => Post | null) {
    this.lists = Object.fromEntries(Object.entries(this.lists).map(([k, l]) => [k, { ...l, posts: l.posts.map(f).filter((p) => p !== null) }]));
  }
  put(x: Talked) {
    this.each((p) => (postId(p) !== x.id ? p : isReview(x) ? { type: 'review', review: x } : { type: 'clip', clip: x }));
  }
  drop(id: string) {
    this.each((p) => (postId(p) === id ? null : p));
  }

  /** Requests, favourites of people you follow, and the number on the tab. */
  async refresh() {
    try {
      const got = await fresh<Summary>(socialPaths.summary);
      if (got) this.info = got.data;
    } catch {
      /* the number on the tab can wait */
    }
  }
  async follow(p: Person, on: boolean): Promise<Person | null> {
    try {
      const now = await socialApi.follow(p.id, on);
      this.changed();
      return now;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return null;
    }
  }
  /** Who you follow is part of every list. */
  changed() {
    app.dirty++;
    void this.refresh();
    for (const k of ['', 'clips', 'reviews']) if (this.lists[this.key(k)]) void this.load(k).catch(() => {});
  }
  /** Someone else signed in. */
  reset() {
    this.lists = {};
    this.info = null;
    this.waiting = 0;
    this.kind = '';
    this.read = [];
  }
}
export const social = new Social();

/** Makes a picture of the right shape and size in the browser, so a phone's photo isn't sent whole. */
export async function shrink(from: Blob, width: number, height: number): Promise<Blob> {
  const url = URL.createObjectURL(from);
  try {
    const img = new Image();
    img.src = url;
    await img.decode().catch(() => { throw new Error('That isn’t a picture this browser can read.'); });
    const k = Math.max(width / img.naturalWidth, height / img.naturalHeight);
    const c = document.createElement('canvas');
    c.width = width;
    c.height = height;
    const w = img.naturalWidth * k, h = img.naturalHeight * k;
    const g = c.getContext('2d')!;
    g.fillStyle = '#111';
    g.fillRect(0, 0, width, height);
    g.imageSmoothingQuality = 'high';
    g.drawImage(img, (width - w) / 2, (height - h) / 2, w, h);
    return await new Promise((ok, no) => c.toBlob((b) => (b ? ok(b) : no(new Error('The picture couldn’t be made smaller.'))), 'image/jpeg', 0.88));
  } finally {
    URL.revokeObjectURL(url);
  }
}
