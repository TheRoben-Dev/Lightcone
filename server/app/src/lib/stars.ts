// Ratings are 1 to 10 points, half a star each. 0 is none.

/** "4.5" for 9 points. */
export const starsOf = (points: number) => String(points / 2);

/** How much of star `n` (1 to 5) is lit: nothing, half or all of it. */
export const fillOf = (points: number, n: number) => Math.max(0, Math.min(2, points - 2 * (n - 1))) as 0 | 1 | 2;

/** The same, counted in whole stars: what the words for a rating go by. */
export const wholeOf = (points: number) => Math.ceil(points / 2);
