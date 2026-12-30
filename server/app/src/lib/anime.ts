// What the Anime page and anime titles show: names in the chosen language, the Japanese labels on the
// paper strips, and how the library is sorted into seasons, genres and studios.
import { get, post, type Item } from './api';
import { app } from './store.svelte';

export interface Anime {
  item: Item;
  romaji?: string | null;
  japanese?: string | null;
  studio?: string | null;
  /** "2023-4": autumn 2023. "2023": only the year is known. */
  season?: string | null;
  genres: string[];
  airing: boolean;
  dates: { date: string; season: number; episode: number; last: boolean }[];
  /** Here in Japanese with subtitles, and here dubbed. Null: the files don't say (or it's still being looked up). */
  subbed?: boolean | null;
  dubbed?: boolean | null;
  /** Dubbed for some of its episodes only. */
  partlyDubbed?: boolean;
  started: boolean;
  fit?: { showId: string; after?: number | null; episode?: number | null; left: number } | null;
}
export interface AnimePage { items: Anime[]; resume: Item[]; upNext: Item[]; collections: Item[]; filling: boolean; database: boolean }

export interface Step {
  kind: 'season' | 'movie';
  title: string;
  season?: number | null;
  year?: number | null;
  date?: string | null;
  episodes?: number | null;
  duration?: string | null;
  poster?: string | null;
  id?: string | null;
  owned: boolean;
  watched: boolean;
  started: boolean;
  next: boolean;
  released: boolean;
  episode?: number | null;
  request?: string | null;
  requested: boolean;
}
export interface GuideEpisode { n: number; title: string; id?: string | null; filler: boolean; watched: boolean }
export interface AnimeTitle {
  /** The series it belongs to, when it is here (a series itself: its own). */
  showId?: string | null;
  romaji?: string | null;
  japanese?: string | null;
  studio?: string | null;
  airing?: { date: string; season: number; episode: number } | null;
  dubbed?: boolean | null;
  /** Dubbed for some of its episodes only. */
  partlyDubbed?: boolean;
  audio: '' | 'sub' | 'dub';
  skipIntro?: boolean | null;
  skipFiller: boolean;
  order: Step[];
  arcs?: { name?: string | null; first: number; last: number }[] | null;
  episodes?: GuideEpisode[] | null;
  newer: number;
}

export const animePath = '/api/anime';
export const animeTitlePath = (id: string) => `/api/anime/title?id=${encodeURIComponent(id)}`;
export const animeChoice = (b: { id: string; audio?: 'sub' | 'dub'; skipIntro?: boolean; skipFiller?: boolean }) => post<void>('/api/anime/choice', b);
export const moveAnime = (id: string, anime: boolean) => post<void>('/api/admin/anime', { id, anime });
export const animeTitle = (id: string) => get<AnimeTitle | null>(animeTitlePath(id));

export type Names = { title: string; romaji?: string | null; japanese?: string | null };
/** A title in the language picked on the Anime page; the library's own when that one isn't known. */
export function nameOf(n: Names): string {
  const how = app.settings?.animeTitles;
  return (how === 'romaji' ? n.romaji : how === 'japanese' ? n.japanese : null) || n.title;
}
export const animeName = (a: Anime) => nameOf({ title: a.item.title, romaji: a.romaji, japanese: a.japanese });

const SEASON = ['Winter', 'Spring', 'Summer', 'Autumn'];
const KANJI = ['冬', '春', '夏', '秋'];
const GENRES: Record<string, string> = {
  Action: 'アクション', Adventure: '冒険', Comedy: 'コメディ', Drama: 'ドラマ', Fantasy: 'ファンタジー', 'Sci-fi': 'SF', 'Sci-fi & fantasy': 'SF', Romance: '恋愛',
  Mystery: 'ミステリー', Thriller: 'スリラー', Horror: 'ホラー', Crime: '犯罪', War: '戦争', Music: '音楽', History: '歴史', Historical: '時代劇', 'Shōnen': '少年', 'Shōjo': '少女',
  Seinen: '青年', Josei: '女性', Isekai: '異世界', Mecha: 'ロボット', 'Slice of life': '日常', 'Magical girl': '魔法少女', Sports: 'スポーツ', School: '学園', Supernatural: '怪異',
  Psychological: '心理', Samurai: '侍', Cyberpunk: 'サイバーパンク', Healing: '癒し',
};

export type Kind = 'season' | 'genre' | 'studio';
export interface Group { kind: Kind; id: string; label: string; jp: string; items: Anime[]; covers: string[] }

export function groupLabel(kind: string, id: string): string {
  if (kind !== 'season') return id;
  const [y, q] = id.split('-');
  return q ? `${SEASON[+q - 1]} ${y}` : y;
}
function strip(kind: Kind, id: string): string {
  if (kind === 'genre') return GENRES[id] ?? 'アニメ';
  const [y, q] = id.split('-');
  return q ? `${y}${KANJI[+q - 1]}` : `${y}年`;
}
export const inGroup = (a: Anime, kind: string, id: string) =>
  kind === 'season' ? a.season === id : kind === 'genre' ? a.genres.includes(id) : kind === 'studio' ? a.studio === id : false;

/** The library by season (newest first), genre or studio (most titles first). Neighbours show different covers where they can. */
export function groups(items: Anime[], kind: Kind): Group[] {
  const by = new Map<string, Anime[]>();
  for (const a of items) {
    const ids = kind === 'season' ? [a.season] : kind === 'genre' ? a.genres : [a.studio];
    for (const id of ids) if (id) (by.get(id) ?? by.set(id, []).get(id)!).push(a);
  }
  // A genre with one title in it says nothing the title doesn't.
  let list = [...by].filter(([, of]) => kind !== 'genre' || of.length > 1).map(([id, of]) => ({ kind, id, label: groupLabel(kind, id), jp: strip(kind, id), items: of, covers: [] as string[] }));
  list = kind === 'season' ? list.sort((a, b) => b.id.localeCompare(a.id)) : list.sort((a, b) => b.items.length - a.items.length || a.label.localeCompare(b.label));
  const used = new Map<string, number>();
  for (const g of [...list].sort((a, b) => a.items.length - b.items.length)) {
    const posters = [...new Set(g.items.map((a) => a.item.poster).filter((p): p is string => !!p))];
    g.covers = posters.map((p, i) => ({ p, i, n: used.get(p) ?? 0 })).sort((a, b) => a.n - b.n || a.i - b.i).slice(0, 3).map((x) => x.p);
    g.covers.forEach((p, i) => used.set(p, (used.get(p) ?? 0) + (i ? 1 : 2)));
  }
  return list;
}
