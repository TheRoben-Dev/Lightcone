// Talks to Lightcone Server. The device holds only an HttpOnly pairing cookie; every media-server
// URL and token stays on the server.
import { tv } from './tv/shell.svelte';

export type Kind = 'movie' | 'show' | 'episode' | 'collection';

export interface Item {
  id: string;
  title: string;
  kind: Kind;
  subtitle?: string | null;
  year?: number | null;
  overview?: string | null;
  genres: string[];
  duration?: number | null;
  durationText?: string | null;
  poster?: string | null;
  /** Collections without artwork of their own: posters of a few titles in it, front one first. */
  covers?: string[] | null;
  parentId?: string | null;
  parentTitle?: string | null;
  index?: number | null;
  season?: number | null;
  seasonTitle?: string | null;
  source: string;
  sourceName: string;
  playable: boolean;
  watched: boolean;
  position?: number | null;
  unwatched?: number | null;
  onWatchlist: boolean;
  contentRating?: string | null;
  rating?: number | null;
  notInLibrary: boolean;
  collections: string[];
  directors: string[];
  added?: string | null;
  /** A title the library doesn't have that someone asked for: "open", "declined" or "available". */
  request?: string | null;
  anime?: boolean | null;
  /** A show with episodes seen or begun. */
  started?: boolean | null;
  /** In Continue watching. */
  continuing?: boolean | null;
}

/** Why a title is on the watchlist. `arrived`: it came to the library after it was saved, not long ago. */
export interface WatchNote { saved?: string | null; from?: { id: string; name: string; username?: string | null; color: number; picture?: string | null } | null; note?: string | null; votes?: number | null; arrived: boolean }
export interface Watchlist { items: Item[]; offServer: Item[]; saved: Item[]; about?: Record<string, WatchNote> }

export interface Row { id: string; title: string; wide: boolean; items: Item[] }
export interface Season { key: number; number?: number | null; title: string; poster?: string | null; episodes: Item[] }
export interface Person { name: string; role?: string | null; job: string; credit: string; photo?: string | null; key: string; sourceId: string }
export interface Extra { title: string; kind: string; duration?: number | null; thumb?: string | null; key: string }
export interface Marker { kind: string; start: number; end: number; final: boolean; label: string }
export interface Trivia { text: string; section?: string | null; url?: string | null }

export interface ItemPage {
  item: Item;
  show?: Item | null;
  seasons?: Season[] | null;
  children?: Item[] | null;
  next?: Item | null;
  nextEpisode?: Item | null;
  people?: Person[] | null;
  extras?: Extra[] | null;
  similar: Item[];
  series?: Item[] | null;
  markers?: Marker[] | null;
  canCast?: boolean;
  /** "Previously": the episode before this one, when the show rested for a while. */
  recap?: { episode: Item; last?: string | null } | null;
  trivia?: Record<string, unknown> | null;
  /** The library has it after all: go to this item instead. */
  redirect?: string;
  database?: About | null;
}

/** What the movie database (TMDB) knows about a title. */
export interface About {
  id: string;
  tagline?: string | null;
  backdrop?: string | null;
  trailer?: string | null;
  released: boolean;
  releaseDate?: string | null;
  seasons: { number: number; title: string; year?: number | null; episodes: number; poster?: string | null; owned: boolean }[];
  missing: number[];
  request?: { status: string; seasons: number[]; mine: boolean; votes: number } | null;
}
export interface Discover { ready: boolean; genres: { id: string; name: string }[]; openRequests: number }
export interface DiscoverPage { title: string; kind: string; both: boolean; items: Item[]; page: number; pages: number }
export interface DiscoverSearch { items: Item[]; people: Person[]; page: number; pages: number }
export interface MediaRequest {
  id: string;
  itemId: string;
  title: string;
  year?: number | null;
  kind: Kind;
  poster?: string | null;
  seasons: number[];
  asked: string;
  status: 'open' | 'declined' | 'available';
  closed?: string | null;
  /** Names, for admins only. */
  people: string[];
  /** You asked for it or voted for it. */
  mine: boolean;
  votes: number;
}

export interface AudioTrack { index: number; codec: string; channels: number; language?: string | null; title?: string | null; default: boolean }
export interface SubResult { id: string; title: string; provider: string; language: string; score?: number | null; hearingImpaired: boolean; downloads?: number | null }
/** A picked track, as remembered for next time. */
export interface TrackMark { index: number; language?: string | null; title?: string | null; forced?: boolean }
export interface SubtitleTrack { index: number; codec: string; language?: string | null; title?: string | null; default: boolean; forced: boolean; image: boolean; synced?: number | null }

/** What a Google Cast screen is doing; the server is in charge of it, this page is a remote. */
export interface CastState {
  key: string;
  name: string;
  item?: Item | null;
  next?: Item | null;
  state: 'loading' | 'playing' | 'paused' | 'ended';
  position: number;
  duration: number;
  volume: number;
  muted: boolean;
  audio?: number | null;
  audioTracks: AudioTrack[];
  subtitle?: number | null;
  subtitles: SubtitleTrack[];
  markers: Marker[];
  reason?: string | null;
  stillWatching: boolean;
  error?: string | null;
  ending?: { item: Item; ticket?: Ticket | null; review: boolean; season?: SeasonOf | null; whole?: boolean } | null;
}
export interface CastTarget { key: string; name: string; product: string; address?: string; manual?: boolean }
export interface CastPlayBody { id: string; target: string; position: number; audio?: number | null; subtitle?: number | null; subtitlesOff?: boolean; subDelay?: number; audioDelay?: number; quality?: string | null; shuffle?: string | null; list?: string | null }

export interface PlayResponse {
  session: string;
  mode: 'direct' | 'remux' | 'transcode' | 'server';
  url: string;
  /** The same stream for a TV, which has no sign-in: the address holds a key for this stream alone. */
  tvUrl: string;
  offset: number;
  duration: number;
  audio?: number | null;
  audioTracks: AudioTrack[];
  subtitles: SubtitleTrack[];
  markers: Marker[];
  reason: string;
  chapters: { start: number; title?: string | null }[];
  subtitlePick?: number | null;
  choice?: { audio?: string | null; subtitle?: string | null; subtitlesOff: boolean; speed?: number | null; subDelay?: number | null; audioDelay?: number | null; skipIntro?: boolean | null; skipFiller?: boolean } | null;
  /** Dubbed anime: show only a track for signs and songs. */
  signsOnly?: boolean;
  audioDelay: number;
  quality: string;
  canConvert: boolean;
}

/** One seek preview: an image, and the part of it to show (all of it when width is 0). */
export interface PreviewFrame { url: string; x: number; y: number; width: number; height: number; at: number }
export interface MyCollection { id: string; name: string; count: number; has: boolean }

export type Role = 'owner' | 'admin' | 'member' | 'kids';
export interface Account {
  id: string;
  username: string;
  name: string;
  role: Role;
  color: number;
  /** Still gets in with an old 4-digit PIN, once. */
  hasPin: boolean;
  hasPassword: boolean;
  /** Nothing opens before they have picked a password of their own. */
  needsPassword?: boolean;
  picture?: string | null;
  maxRating?: number | null;
  /** The best streaming quality an admin lets them have. */
  maxQuality?: string | null;
  mayUpload: boolean;
  created?: string | null;
}
export interface Hello { name: string; version: string; setup: boolean; paired: boolean; device?: string | null; account?: Account | null; jellyfin: string; secure: boolean; clips?: boolean; /** Someone here still has a PIN and no password. */ pins?: boolean }

/** Avatar colours by Account.color: amber, teal, rose, violet, lime, sky, orange, slate (as on the server and in the app). */
export const avatarColors = ['#e8a33d', '#2fb7a4', '#e5546b', '#a46cf0', '#9bcf3a', '#4f9cff', '#f07a3c', '#8494a8'];

export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message);
  }
}

/** The OpenSubtitles account behind subtitle search (Settings › Server). */
export interface SubAccount { state: 'off' | 'working' | 'ready'; username?: string | null; step?: string | null; error?: string | null }

let onUnpaired: (() => void) | null = null;
/** Called when the server says this device isn't paired any more, or no one is signed in on it. */
export function whenUnpaired(fn: () => void) {
  onUnpaired = fn;
}

let onPassword: (() => void) | null = null;
/** Called when the server wants a new password before anything else (an admin reset it). */
export function whenPassword(fn: () => void) {
  onPassword = fn;
}

let answered: ((res: Response) => void) | null = null;
/** Called with every answer from the server. */
export function onAnswer(fn: (res: Response) => void) {
  answered = fn;
}

/** The answer as text, for the page cache (cache.ts), which compares it with what it already has. */
export const getText = (path: string, within?: number) => send('GET', path, undefined, within);

async function call<T>(method: string, path: string, body?: unknown, within?: number): Promise<T> {
  const text = await send(method, path, body, within);
  try {
    return (text ? JSON.parse(text) : null) as T;
  } catch {
    return null as T;
  }
}

/** `within`: gives up after so many ms. After a phone slept or changed networks an answer may never come, and never fail either. */
async function send(method: string, path: string, body?: unknown, within?: number): Promise<string> {
  const res = await fetch(path, {
    method,
    signal: within ? AbortSignal.timeout?.(within) : undefined,
    credentials: 'same-origin',
    headers: body === undefined ? {} : { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  answered?.(res);
  const text = await res.text();
  if (res.ok) return text;
  let data: any = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {
    data = null;
  }
  if (res.status === 401) {
    onUnpaired?.();
    throw new ApiError(401, 'You’re signed out. Sign in again.');
  }
  if (res.status === 403 && data?.error === 'set-password') {
    onPassword?.();
    throw new ApiError(403, 'Pick a password first.');
  }
  throw new ApiError(res.status, (data && data.error) || `The server said ${res.status}.`);
}

export const get = <T>(path: string) => call<T>('GET', path);
export const post = <T>(path: string, body: unknown = {}, within?: number) => call<T>('POST', path, body, within);
export const put = <T>(path: string, body: unknown) => call<T>('PUT', path, body);
export const del = <T>(path: string) => call<T>('DELETE', path);
export const patch = <T>(path: string, body: unknown) => call<T>('PATCH', path, body);


export const api = {
  hello: () => get<Hello>('/api/hello'),
  pair: (code: string, name: string) => post<{ device: string; account: Account }>('/api/pair', { code, name }),
  signup: (b: { username: string; displayName: string; password: string; deviceName: string }) => post<{ account: Account }>('/api/signup', b),
  setup: (b: { code: string; username: string; password: string; displayName: string; deviceName: string }) => post<{ account: Account }>('/api/setup', b),
  login: (username: string, password: string, deviceName: string) => post<{ account: Account }>('/api/login', { username, password, deviceName }),
  logout: () => post('/api/logout'),
  me: () => get<Account>('/api/me'),
  saveMe: (b: { displayName?: string; color?: number }) => put<Account>('/api/me', b),
  setPassword: (current: string, password: string) => post('/api/me/password', { current, password }),
  state: () => get<{ version: string; sources: { id: string; name: string; type: string; status: string; online: boolean; items: number }[]; plex: { signedIn: boolean; name?: string }; libraryVersion: number }>('/api/state'),
  item: (id: string) => get<ItemPage>(`/api/item?id=${encodeURIComponent(id)}`),
  discover: () => get<Discover>('/api/discover'),
  search: (q: string) => get<Item[]>(`/api/search?q=${encodeURIComponent(q)}`),
  discoverList: (id: string, kind = '', page = 1) => get<DiscoverPage>(`/api/discover/list/${encodeURIComponent(id)}?kind=${kind}&page=${page}`),
  discoverSearch: (q: string, page = 1) => get<DiscoverSearch>(`/api/discover/search?q=${encodeURIComponent(q)}&page=${page}`),
  person: (id: string) => get<{ name: string; photo?: string | null; bio?: string | null; known?: string | null; items: Item[] }>(`/api/discover/person/${encodeURIComponent(id)}`),
  about: (id: string) => get<About | null>(`/api/discover/about?id=${encodeURIComponent(id)}`),
  setTmdbKey: (key: string) => post<{ ready: boolean }>('/api/admin/tmdb', { key }),
  clearTmdbKey: () => del<{ ready: boolean }>('/api/admin/tmdb'),
  subAccount: () => get<SubAccount>('/api/admin/subtitles'),
  setSubAccount: (username: string, password: string) => post('/api/admin/subtitles', { username, password }),
  clearSubAccount: () => del<SubAccount>('/api/admin/subtitles'),
  requests: () => get<MediaRequest[]>('/api/requests'),
  request: (id: string, seasons: number[] = []) => post<MediaRequest>('/api/requests', { id, seasons }),
  voteRequest: (id: string, on: boolean) => post<MediaRequest | null>('/api/requests/vote', { id, on }),
  withdrawRequest: (id: string) => del(`/api/requests?id=${encodeURIComponent(id)}`),
  closeRequest: (id: string, status: 'declined' | 'available' | 'removed') => post('/api/admin/requests', { id, status }),
  collections: (kind?: string) => get<Item[]>(`/api/collections${kind ? `?kind=${kind}` : ''}`),
  /** `season`: only that season of a show (its key). */
  setWatched: (id: string, on: boolean, when?: string, season?: number) => post<WatchedResult>('/api/watched', { id, on, when, season }),
  resetProgress: (id: string, season?: number) => post<Item>('/api/progress/reset', { id, season }),
  setContinue: (id: string, on: boolean) => post<Item>('/api/continue', { id, on }),
  removeMemory: (t: Ticket) => del(`/api/memories?id=${encodeURIComponent(t.itemId)}&number=${t.number}`),
  setWatchlist: (id: string, on: boolean) => post<Item>('/api/watchlist', { id, on }),
  progress: (id: string, position: number, duration: number | null, state: 'playing' | 'paused' | 'stopped', preShow = false) =>
    post<ProgressResult>('/api/progress', { id, position, duration, state, preShow }),
  subSearch: (id: string, lang: string) => get<SubResult[]>(`/api/subsearch?id=${encodeURIComponent(id)}&lang=${encodeURIComponent(lang)}`),
  subSync: (session: string, index: number, reset = false) => post<SubtitleTrack>('/api/subsync', { session, index, reset }),
  subFetch: (session: string, result: string) => post<SubtitleTrack>('/api/subsearch/fetch', { session, result }),
  castTargets: (id: string) => get<{ key: string; name: string; product: string }[]>(`/api/cast/targets?id=${encodeURIComponent(id)}`),
  cast: (id: string, target: string, position: number) => post<{ name: string }>('/api/cast', { id, target, position }),
  gcastDevices: () => get<CastTarget[]>('/api/gcast/devices'),
  gcast: () => get<CastState[]>('/api/gcast'),
  gcastPlay: (b: CastPlayBody) => post<CastState>('/api/gcast/play', b),
  gcastControl: (target: string, command: string, value?: number) => post<CastState>('/api/gcast/control', { target, command, value }),
  gcastAdd: (address: string) => post<CastTarget>('/api/admin/gcast/devices', { address }),
  gcastForget: (key: string) => del<void>(`/api/admin/gcast/devices/${encodeURIComponent(key)}`),
  castControl: (target: string, command: string) => post<void>('/api/cast/control', { target, command }),
  preshow: (id: string) => get<Item[]>(`/api/preshow?id=${encodeURIComponent(id)}`),
  saveMemory: (b: { id: string; number: number; points?: number; note?: string; when?: string }) => put<Ticket>('/api/memories', b),
  tickets: () => get<Ticket[]>('/api/tickets'),
  rate: (id: string, points: number, season?: number) => post<Ticket | null>('/api/rate', { id, points, season }),
  /** `by`: when the film has to be over (ISO), "any" for no limit, null for the usual. */
  usher: (by: string | null = null, another: '' | 'pick' | 'lineup' = '') =>
    get<UsherPick | null>(`/api/usher?offset=${-new Date().getTimezoneOffset()}${by ? `&by=${encodeURIComponent(by)}` : ''}${another === 'pick' ? '&another=true' : another ? '&anotherLineup=true' : ''}`),
  lights: () => get<LightsState>('/api/lights'),
  lightsDiscover: (provider: string) => post<{ provider: string; address: string; name: string; id?: string | null }[]>('/api/lights/discover', { provider }),
  lightsPair: (b: { provider: string; address: string; name?: string; deviceId?: string | null; token?: string }) =>
    post<{ status: 'linked' | 'pending'; key?: string; message?: string; targets?: LightTarget[] }>('/api/lights/pair', b),
  lightsTargets: (key: string) => get<{ targets: LightTarget[]; chosen: string[] }>(`/api/lights/targets?key=${encodeURIComponent(key)}`),
  setLightsTargets: (key: string, targets: string[]) => put('/api/lights/targets', { key, targets }),
  unlinkLights: (key: string) => del(`/api/lights?key=${encodeURIComponent(key)}`),
  testLights: (key: string) => post('/api/lights/test', { key }),
  surprise: (maxMinutes?: number) => post<Item>('/api/surprise', { movies: true, shows: true, maxMinutes }),
  play: (id: string, start: number, caps: DeviceCaps, opts: { audio?: number | null; quality?: string | null; audioDelay?: number | null; hls?: boolean } = {}) =>
    post<PlayResponse>('/api/play', { id, start, caps, ...opts }),
  next: (b: { after?: string | null; shuffle?: string | null; list?: string | null; played?: string[] }) => post<Item | null>('/api/next', b),
  choice: (b: { id: string; audio?: string; subtitle?: string; subtitlesOff?: boolean; speed?: number; subDelay?: number; audioDelay?: number; audioTrack?: TrackMark; subtitleTrack?: TrackMark }) => post<void>('/api/choice', b),
  preview: (id: string, t: number) => get<PreviewFrame | null>(`/api/preview?id=${encodeURIComponent(id)}&t=${t.toFixed(1)}`),
  titlesWith: (source: string, key: string, name: string) => get<Item[]>(`/api/titleswith?source=${encodeURIComponent(source)}&key=${encodeURIComponent(key)}&name=${encodeURIComponent(name)}`),
  homeSections: () => get<{ id: string; name: string; hidden: boolean }[]>('/api/home/sections'),
  myCollections: (item?: string) => get<MyCollection[]>(`/api/mycollections${item ? `?item=${encodeURIComponent(item)}` : ''}`),
  createCollection: (name: string, item?: string) => post<{ id: string; name: string }>('/api/mycollections', { name, item }),
  renameCollection: (id: string, name: string) => put<void>(`/api/mycollections/${id}`, { name }),
  setInCollection: (id: string, item: string, on: boolean) => put<void>(`/api/mycollections/${id}`, { item, on }),
  deleteCollection: (id: string) => del<void>(`/api/mycollections/${id}`),
  stop: (session: string) => del(`/api/play/${session}`),
  settings: () => get<{ app: AppSettings; web: WebSettings }>('/api/settings'),
  saveSettings: (app?: AppSettings, web?: WebSettings) => put<{ app: AppSettings; web: WebSettings }>('/api/settings', { app, web }),
  devices: () => get<{ id: string; name: string; paired: string; lastSeen: string; current: boolean; kind: string; account?: string | null }[]>('/api/devices'),
  pairCode: () => post<{ code: string; minutes: number }>('/api/pair/code'),
  update: (check = false) => get<UpdateInfo>(`/api/update${check ? '?check=true' : ''}`),
  applyUpdate: () => post<{ restarting: boolean }>('/api/update'),
};

export interface Ticket { itemId: string; title: string; year?: number | null; poster?: string | null; when: string; runtime?: number | null; seat: string; number: number; /** The rating out of ten, half a star each; 0 is none. */ points: number; genre?: string | null; director?: string | null; note?: string | null; /** Printed by marking it watched, so its time of day means nothing. */ marked?: boolean; inLibrary: boolean; /** Shared without its date and seat. */ hidden?: boolean }
/** A film Lightcone doesn't have, seen somewhere else. */
export const elsewhere = (t: Ticket) => t.itemId.startsWith('tmdb:');
/** Every movie watched, for the Scrapbook. */
export interface Memories {
  tickets: Ticket[];
  undated: Item[];
  shows: { episodes: number; finished: number; top: { title: string; hours: number; count: number; itemId?: string | null }[] };
  week: { hours: number; streak: number; longestStreak: number };
}
/** Marking a movie watched asks for its rating, like finishing it in the player. */
/** A season of a show, where it is what a review is about. */
export interface SeasonOf { number: number; title: string }
/** `show`: what to review when the last episode of a show or season ended or was marked. `whole`: the show itself, which ended with `season`. */
export interface WatchedResult { item: Item; ticket?: Ticket | null; review: boolean; show?: Item | null; season?: SeasonOf | null; whole?: boolean }
export interface ProgressResult { hint?: string | null; ticket?: Ticket | null; review: boolean; show?: Item | null; season?: SeasonOf | null; whole?: boolean; lights: string }
export interface UsherPick { item: Item | null; endsAt: string | null; by: string | null; lateShow: boolean; evening: boolean; times: string[]; shortestEndsAt: string | null; lineup: UsherLineup | null }
export interface UsherLineup { id: string; title: string; why: string; endsAt: string; films: { item: Item; startsAt: string; endsAt: string }[] }
export interface LightTarget { id: string; name: string; kind: string }
export interface LightsState {
  any: boolean;
  down: boolean;
  error?: string | null;
  providers: { id: string; name: string; summary: string; pairing: 'button' | 'token' | 'none' | 'shortcuts'; pairHint: string }[];
  links: { key: string; provider: string; address: string; name: string; targets: string[]; providerName: string }[];
}

export interface UpdateInfo {
  current: string;
  latest?: { tag: string; version: string; test: boolean; notes: string } | null;
  available: boolean;
  canSelfUpdate: boolean;
  install: string;
  checkedAt?: string | null;
  error?: string | null;
  /** When GitHub answers again, if this network asked it too often. */
  retryAt?: string | null;
}

// Settings mirror Lightcone's settings.json (camelCase over the wire).
export type AppSettings = Record<string, any> & {
  theme: string;
  accents: Record<string, string>;
  reduceMotion: boolean;
  animatedBackground: boolean;
  soundVolume: number;
  seekBack: number;
  seekForward: number;
  subtitleLanguages: string[];
  audioLanguages: string[];
  subtitleScale: number;
  upNextSeconds: number;
  autoSkipIntro: boolean;
  animeTitles?: 'english' | 'romaji' | 'japanese';
  animeAudio?: '' | 'sub' | 'dub';
  demoLibrary: boolean;
  projectorIntro: boolean;
  trivia: boolean;
  hideSpoilers: boolean;
  quality: string;
  qualityAway: string;
  language: string;
};
export type WebSettings = { channel: string; autoUpdate: boolean; updateHour: number };

export interface DeviceCaps {
  hls: boolean; hevc: boolean; av1: boolean; hdr: boolean; dolbyVision: boolean; ac3: boolean; eac3: boolean; flac: boolean;
  /** Native players (TV shells): Matroska / WebM direct play, in-player track switching, DTS / TrueHD / Opus. */
  mkv?: boolean; tracks?: boolean; dts?: boolean; trueHd?: boolean; opus?: boolean;
}

/** What this browser (or the TV shell's native player) can decode, so the server picks direct play, remux or conversion. */
export function deviceCaps(): DeviceCaps {
  return { ...browserCaps(), ...tv.caps() };
}

function browserCaps(): DeviceCaps {
  const v = document.createElement('video');
  const can = (t: string) => v.canPlayType(t) !== '' || (typeof MediaSource !== 'undefined' && MediaSource.isTypeSupported?.(t));
  const hevc = !!(can('video/mp4; codecs="hvc1.1.6.L153.B0"') || can('video/mp4; codecs="hvc1"'));
  const av1 = !!can('video/mp4; codecs="av01.0.08M.08"');
  const hdr = typeof matchMedia !== 'undefined' && matchMedia('(dynamic-range: high)').matches;
  // Native HLS on Apple devices (AirPlay and PiP need it); elsewhere hls.js over MSE is more reliable
  // than newer Chromium's partial native HLS, which can't parse fMP4 segments.
  const apple = /Apple/.test(navigator.vendor);
  const mse = typeof MediaSource !== 'undefined' || 'ManagedMediaSource' in window;
  return {
    hls: v.canPlayType('application/vnd.apple.mpegurl') !== '' && (apple || !mse),
    hevc,
    av1,
    hdr,
    dolbyVision: !!can('video/mp4; codecs="dvh1.05.06"'),
    ac3: !!can('audio/mp4; codecs="ac-3"'),
    eac3: !!can('audio/mp4; codecs="ec-3"'),
    flac: !!can('audio/mp4; codecs="flac"'),
  };
}

export function fmtTime(s: number): string {
  s = Math.max(0, Math.floor(s));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = s % 60;
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${String(sec).padStart(2, '0')}` : `${m}:${String(sec).padStart(2, '0')}`;
}
