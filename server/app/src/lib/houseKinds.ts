// The audience's reactions: what they are called and their small pictures. Apart from house.ts, so a button
// doesn't bring along everything that draws them big.
import popcornPic from '../assets/house/popcorn.webp';
import tomatoPic from '../assets/house/tomato.webp';
import laughPic from '../assets/house/laugh.webp';
import gaspPic from '../assets/house/gasp.webp';
import boomPic from '../assets/house/boom.webp';

/** In the order of the buttons, and of Shift and a number. */
export const KINDS = ['popcorn', 'tomato', 'laugh', 'gasp', 'boom'] as const;
export type Throw = (typeof KINDS)[number];
export const names: Record<Throw, string> = {
  popcorn: 'Throw popcorn', tomato: 'Throw a tomato', laugh: 'Laugh out loud', gasp: 'Can’t believe it', boom: 'Blow up the screen',
};
export const pictures: Record<Throw, string> = { popcorn: popcornPic, tomato: tomatoPic, laugh: laughPic, gasp: gaspPic, boom: boomPic };
