// The Social tab: people, their pages, and a feed of what you and the people you follow shared. Nobody
// is ever suggested; people are found by typing their name.
import { del, get, post, put, type Item, type Ticket } from './api';
import { fresh, peek } from './cache';
import { clipView, clipsApi, type Clip, type ClipComment } from './clips.svelte';
import { live } from './live';
import { app } from './store.svelte';
import type { Given } from './awards.svelte';

export interface By { id: string; name: string; username?: string | null; color: number; picture?: string | null }
/** Someone named with @ in a comment. */
export interface Named { word: string; name: string; username: string }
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
  /** The rating out of ten, half a star each; 0 is none. */
  points: number;
  /** One season of the show. */
  season?: number | null;
  seasonTitle?: string | null;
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
  awards: Given[];
  /** On your top shelf. */
  pinned: boolean;
}
/** A few seconds of a movie or an episode, as a message carries it. */
export interface SceneCard {
  id: string;
  kind: 'movie' | 'show';
  title: string;
  year?: number | null;
  season?: number | null;
  number?: number | null;
  /** The episode's own name. */
  episode?: string | null;
  /** Seconds. */
  length: number;
  width: number;
  height: number;
  spoiler: boolean;
  /** And you haven't watched the title. */
  cover: boolean;
  /** Where the title's page is, if it has one here. */
  page?: string | null;
}
/** One that was posted. */
export interface Scene extends SceneCard {
  text?: string | null;
  added: string;
  mine: boolean;
  by: By;
  likes: number;
  liked: boolean;
  likers: string[];
  comments: number;
  lately: ClipComment[];
  awards: Given[];
  pinned: boolean;
}
/** "S2 · E3 · The Episode", or the movie's year. */
export const sceneFrom = (x: SceneCard) => (x.season != null ? [`S${x.season} · E${x.number ?? '?'}`, x.episode].filter(Boolean).join(' · ') : x.year ? String(x.year) : '');
/** What people say about one episode. */
export interface EpisodeTalk { episode: string; id?: string | null; comments: number; open: boolean; lately: ClipComment[] }
export type Post = { type: 'clip'; clip: Clip } | { type: 'review'; review: Review } | { type: 'scene'; scene: Scene };
/** What a post is about. */
export const postOf = (p: Post): Clip | Review | Scene => (p.type === 'clip' ? p.clip : p.type === 'scene' ? p.scene : p.review);
export interface Favorite { itemId: string; title: string; year?: number | null; poster?: string | null; page?: string | null }
export interface Page { person: Person; bio: string; banner?: string | null; open: boolean; followers: number; following: number; clips?: number | null; /** Screenshots. */ shots?: number | null; reviews?: number | null; scenes?: number | null; favorites?: Favorite[] | null; shelf?: Post[] | null; awards?: { kind: string; count: number }[] | null; taste?: Taste | null; guesses?: HitRate | null }
/** How often someone guesses what friends give a title; a hit is within half a star. `need`: so many more before others see it. */
export interface HitRate { count: number; hits: number; spot: number; need: number; percent: number }
export interface TasteTitle { title: string; year?: number | null; poster?: string | null; mine: number; theirs: number; page?: string | null }
export interface Taste { common: number; /** So many more titles in common before there is a number. */ need: number; percent?: number | null; apart: TasteTitle[]; loved: TasteTitle[] }
export interface ListTitle { itemId: string; kind: 'movie' | 'show'; title: string; year?: number | null; poster?: string | null; by: By; at: string; item?: Item | null; page?: string | null; mayRemove: boolean }
/** A list of movies and shows that friends follow or add to. */
export interface SharedList { id: string; name: string; about?: string | null; by: By; mine: boolean; mayAdd: boolean; changed: string; count: number; followers: number; follows: boolean; helpers: By[]; covers: string[]; titles?: ListTitle[] | null }
export interface MyPage { bio: string; private: boolean; hideDates: boolean; picture?: string | null; banner?: string | null; favorites: Favorite[]; savefile: boolean }
export interface Summary { requests: Person[]; loved: Review[]; following: number; savefile: boolean; /** There are screenshots to see. */ shots: boolean; /** There are scenes to see. */ scenes?: boolean }
export interface Follows { following: Person[]; followers: Person[]; asked: Person[]; /** Ids of people you follow who can't see your page. */ outside: string[] }
/** What the people you follow made of one title. */
export interface About { stars?: number | null; rated: number; reviews: Review[] }
type Saved = { ticket: Ticket | null; review: Review | null; /** For a show: how many of its seasons you rated, and their median once that is all of them. */ seasons?: number | null; suggest?: number | null };
/** "The Show · Season 2". */
export const reviewName = (r: Review) => (r.season == null ? r.title : `${r.title} · ${r.seasonTitle ?? `Season ${r.season}`}`);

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
  scene: (id: string) => get<Scene>(`/api/social/scenes/${id}`),
  share: (b: { itemId: string; start: number; end: number; text: string; spoiler: boolean; share: boolean; to: string[]; session: string; audio?: number | null; subtitle?: number | null; subDelay: number; audioDelay: number }) => post<{ id: string }>('/api/social/scenes', b),
  unshare: (id: string) => del(`/api/social/scenes/${id}`),
  /** What was written about a title before, and its ticket. */
  before: (id: string, number?: number, season?: number) => get<Saved>(`/api/social/review?id=${encodeURIComponent(id)}${number ? `&number=${number}` : ''}${season != null ? `&season=${season}` : ''}`),
  save: (b: { itemId: string; number?: number; season?: number; points: number; text: string; share: boolean; spoiler: boolean }) => post<Saved>('/api/social/reviews', b),
  remove: (id: string) => del(`/api/social/reviews/${id}`),
  pin: (about: string, on: boolean) => post<{ pinned: boolean }>('/api/social/shelf', { about, on }),
  episode: (id: string, anyway = false) => get<EpisodeTalk>(`/api/social/episode?id=${encodeURIComponent(id)}${anyway ? '&anyway=true' : ''}`),
  send: (b: { to: string[]; itemId: string; note: string; guesses?: Record<string, number> }) => post<{ sent: number }>('/api/social/send', b),
};

const list = (id: string) => `/api/social/lists/${id}`;
export const listsApi = {
  make: (b: { name?: string; about?: string; helpers?: string[]; collection?: string }) => post<SharedList>('/api/social/lists', b),
  edit: (id: string, b: { name?: string; about?: string; helpers?: string[] }) => put<SharedList>(list(id), b),
  remove: (id: string, keep: boolean) => del(`${list(id)}${keep ? '?keep=true' : ''}`),
  follow: (id: string, on: boolean) => post<SharedList>(`${list(id)}/follow`, { on }),
  leave: (id: string) => post(`${list(id)}/leave`),
  put: (id: string, itemId: string, on: boolean) => post<SharedList>(`${list(id)}/titles`, { itemId, on }),
};
export const listPath = (id: string) => `/social/list/${id}`;

export const socialPaths = {
  lists: (who = '') => `/api/social/lists${who ? `?who=${who}` : ''}`,
  list,
  episodes: (show: string) => `/api/social/episodes?show=${encodeURIComponent(show)}`,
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

// ---------------- likes and comments, the same under a clip, a review and a scene ----------------

export type Talked = Clip | Review | Scene | EpisodeTalk;
export const isEpisode = (x: Talked): x is EpisodeTalk => !('likes' in x);
export const isReview = (x: Talked): x is Review => 'points' in x;
export const isScene = (x: Talked): x is Scene => 'length' in x;
const at = (x: Review | Scene) => `/api/social/${isScene(x) ? 'scenes' : 'reviews'}/${x.id}`;
const ours = (x: Talked): x is Review | Scene => isReview(x) || isScene(x);
export const talk = {
  like: (x: Clip | Review | Scene, on: boolean): Promise<Clip | Review | Scene> => (ours(x) ? post<Review | Scene>(`${at(x)}/like`, { on }) : clipsApi.like(x.id, on)),
  comments: (x: Talked): Promise<ClipComment[]> => (isEpisode(x) ? Promise.resolve([...x.lately].reverse()) : ours(x) ? get<ClipComment[]>(`${at(x)}/comments`) : clipsApi.comments(x.id)),
  say: (x: Talked, text: string, to?: string): Promise<Talked> => (isEpisode(x) ? post<EpisodeTalk>('/api/social/episode', { id: x.episode, text, to }) : ours(x) ? post<Review | Scene>(`${at(x)}/comments`, { text, to }) : clipsApi.comment(x.id, text, to)),
  unsay: (x: Talked, comment: string): Promise<Talked> => (isEpisode(x) ? del<EpisodeTalk>(`/api/social/episode/${comment}?id=${encodeURIComponent(x.episode)}`) : ours(x) ? del<Review | Scene>(`${at(x)}/comments/${comment}`) : clipsApi.uncomment(x.id, comment)),
  /** Everywhere this post shows. */
  put(x: Talked) {
    if (isEpisode(x)) return;
    if (!ours(x)) clipView.put(x);
    social.put(x);
  },
};

// ---------------- the feed ----------------

interface Part { posts: Post[]; next: string | null }
export const postId = (p: Post) => postOf(p).id;

class Social {
  constructor() {
    // The server has cut a scene that was shared from here.
    live.on<{ ok: boolean; shared: boolean; sent: number }>('scene', (n) => {
      if (!n.ok) return app.notify('The scene couldn’t be made. Try sharing it again.', 'error');
      app.notify(n.shared ? (n.sent ? 'Your scene is on Social, and sent' : 'Your scene is on Social') : 'Your scene is sent', 'good');
      if (n.shared) this.changed();
    });
  }
  /** By what it shows: "" or "clips", "screenshots", "scenes" or "reviews", and for one person's page their id. */
  lists = $state.raw<Record<string, Part>>({});
  info = $state.raw<Summary | null>(null);
  /** New posts that came while the feed was being read; they wait for a tap so nothing jumps. */
  waiting = $state(0);
  kind = $state<'' | 'clips' | 'screenshots' | 'scenes' | 'reviews' | 'lists'>('');
  /** Spoilers you chose to see. */
  private read = $state.raw<string[]>([]);
  covered = (r: { id: string; cover: boolean }) => r.cover && !this.read.includes(r.id);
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
      for (const p of first.posts) if (known.has(postId(p))) this.put(postOf(p));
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
  put(x: Clip | Review | Scene) {
    this.each((p) => (postId(p) !== x.id ? p : isReview(x) ? { type: 'review', review: x } : isScene(x) ? { type: 'scene', scene: x } : { type: 'clip', clip: x }));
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
    for (const k of ['', 'clips', 'screenshots', 'scenes', 'reviews']) if (this.lists[this.key(k)]) void this.load(k).catch(() => {});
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
