// Guessing what a friend will give a title you send them. They learn that you guessed, and the number
// only once they've rated it.
import { get, post, type Item } from './api';
import { live } from './live';
import { notices } from './notices.svelte';
import type { By } from './social.svelte';
import { starsOf } from './stars';
import { app } from './store.svelte';

/** Under a title in the chat. `points` is 0 for the friend until they've rated it. */
export interface Guessed {
  id: string;
  state: 'open' | 'done' | 'passed';
  points: number;
  rating: number;
  /** You rated the title before, and can show that. */
  had: boolean;
  /** You haven't, and this is the title in your library. */
  rate?: Item | null;
}
/** By friend, before a title is sent: the guess that is still open, or why there can't be one. */
export type Ahead = Record<string, { points: number; closed?: 'rated' | 'guessed' | null }>;

export const guessApi = {
  ahead: (item: string) => get<Ahead>(`/api/guesses?id=${encodeURIComponent(item)}`),
  waiting: (item: string) => get<{ id: string; by: By }[]>(`/api/guesses/waiting?id=${encodeURIComponent(item)}`),
  pass: (id: string) => post(`/api/guesses/${id}/pass`),
  show: (id: string) => post(`/api/guesses/${id}/show`),
};

/** "4½", as the notifications write it. */
const half = (points: number) => starsOf(points).replace('.5', '½');
export const starsSaid = (points: number) => (points === 2 ? '1 star' : points === 1 ? 'half a star' : `${half(points)} stars`);
export const verdict = (guess: number, rating: number) => (guess === rating ? 'spot on' : `${starsSaid(Math.abs(guess - rating))} off`);

/** You just rated something friends had guessed about, or a friend rated what you guessed. */
export function hearGuesses() {
  live.on<{ who: { name: string; points: number; rating: number }[] }>('guess', ({ who }) => {
    const text = who.length === 1 ? `${who[0].name} guessed ${starsSaid(who[0].points)}: ${verdict(who[0].points, who[0].rating)}` : `Guessed: ${who.slice(0, 4).map((w) => `${w.name} ${half(w.points)}`).join(', ')}`;
    // After the one that says it's rated.
    setTimeout(() => app.notify(text, 'good'), 2600);
  });
  live.on('guessed', () => void notices.refresh());
}
