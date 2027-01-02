// Awards: a few each week for something someone shared or said. Half are from the cinema, half are
// nods to games. Their pictures are in AwardArt.svelte; the server knows them by id (Awards.cs).
import { get, post } from './api';

export type AwardKind = 'ovation' | 'popcorn' | 'reel' | 'twist' | 'scene' | 'onetake' | 'drop' | 'ninja' | 'crown' | 'pull' | 'tamed' | 'planet' | 'bonfire' | 'cake';
export interface Given { kind: AwardKind; count: number; mine: boolean; by: string[] }
/** One someone gave you. No name when they have left. */
export interface Got { id: string; kind: AwardKind; at: string; by?: string | null }
export const gotPath = '/api/awards/got';
export interface Purse { left: number; each: number; /** When new ones come. */ next: string }

export const awardKinds: { id: AwardKind; game: boolean; name: string; line: string; /** Its two metals. */ tone: [string, string] }[] = [
  { id: 'ovation', game: false, name: 'Standing ovation', line: 'The whole room is on its feet.', tone: ['#ffd98a', '#b3541e'] },
  { id: 'popcorn', game: false, name: 'Popcorn moment', line: 'Couldn’t look away.', tone: ['#ffb9a8', '#a32035'] },
  { id: 'reel', game: false, name: 'Golden reel', line: 'One for the archives.', tone: ['#fff0b0', '#a8741a'] },
  { id: 'twist', game: false, name: 'Plot twist', line: 'Nobody saw that coming.', tone: ['#d6b8ff', '#5a2aa0'] },
  { id: 'scene', game: false, name: 'Scene stealer', line: 'Walked in and took the whole thing.', tone: ['#c9d6e6', '#3b4a63'] },
  { id: 'onetake', game: false, name: 'One take', line: 'Nailed it the first time.', tone: ['#a9ecdf', '#15695f'] },
  { id: 'drop', game: true, name: 'Golden drop', line: 'The rarest thing in the chest.', tone: ['#ffe681', '#9a6a00'] },
  { id: 'ninja', game: true, name: 'Space ninja', line: 'Gone before anyone blinked.', tone: ['#a5e9ff', '#1c4d7c'] },
  { id: 'crown', game: true, name: 'Last one standing', line: 'A hundred dropped in. One is left.', tone: ['#bba6ff', '#4630b0'] },
  { id: 'pull', game: true, name: 'Five-star pull', line: 'And on the very first try.', tone: ['#ffd0ee', '#8b2f86'] },
  { id: 'tamed', game: true, name: 'Tamed', line: 'It took berries and a lot of patience.', tone: ['#c9efa0', '#3c6b21'] },
  { id: 'planet', game: true, name: 'New world found', line: 'You’re the first to set foot here.', tone: ['#ffc29a', '#a1385a'] },
  { id: 'bonfire', game: true, name: 'Bonfire lit', line: 'Rest a while. You earned it.', tone: ['#ffc16b', '#5c2412'] },
  { id: 'cake', game: true, name: 'The cake was real', line: 'Against all expectations.', tone: ['#dff1ff', '#47718f'] },
];
export const awardOf = (id: string) => awardKinds.find((k) => k.id === id);

class Awards {
  purse = $state.raw<Purse | null>(null);
  /** What the sheet is open for. */
  on = $state.raw<{ about: string; to: string; mine: boolean; given: Given[] } | null>(null);
  /** Just given here, until the lists around it catch up. */
  private fresh = $state.raw<Record<string, Given[]>>({});
  private sum = (l: Given[]) => l.reduce((n, g) => n + g.count, 0);
  /** They are never taken back, so whichever says more is the newer. */
  of = (about: string, known: Given[]) => (this.fresh[about] && this.sum(this.fresh[about]) > this.sum(known) ? this.fresh[about] : known);

  async load() { this.purse = await get<Purse>('/api/awards'); }
  async give(kind: AwardKind) {
    const about = this.on!.about;
    const got = await post<{ given: Purse; awards: Given[] }>('/api/awards', { about, kind });
    this.purse = got.given;
    this.fresh = { ...this.fresh, [about]: got.awards };
  }
  reset() { this.purse = null; this.on = null; this.fresh = {}; }
}
export const awards = new Awards();
