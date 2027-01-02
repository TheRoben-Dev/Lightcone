// The reactions of a watch party, drawn: what a cinema audience does when something happens on the screen.
// The same drawings are on the buttons, under chat messages and (as sprites) in the air over the film (house.ts).

export const KINDS = ['popcorn', 'tomato', 'laugh', 'gasp', 'tears', 'bravo', 'hush'] as const;
export type Throw = (typeof KINDS)[number];
export const names: Record<Throw, string> = {
  popcorn: 'Throw popcorn', tomato: 'Throw a tomato', laugh: 'Laugh out loud', gasp: 'Lights flicker', tears: 'Pass the tissues', bravo: 'Roses and applause', hush: 'Shh!',
};

const grad = (id: string, a: string, b: string, more = 'x1="0.2" y1="0" x2="0.8" y2="1"') => `<linearGradient id="${id}" ${more}><stop offset="0" stop-color="${a}"/><stop offset="1" stop-color="${b}"/></linearGradient>`;
const ball = (id: string, a: string, b: string, c: string) => `<radialGradient id="${id}" cx="0.36" cy="0.28" r="0.85"><stop offset="0" stop-color="${a}"/><stop offset="0.5" stop-color="${b}"/><stop offset="1" stop-color="${c}"/></radialGradient>`;

const puff = (x: number, y: number, s: number, turn = 0) => `<g transform="translate(${x} ${y}) rotate(${turn}) scale(${s})"><path d="M-9 3c-5-1-6-8-1-10 0-6 8-8 11-3 5-3 11 2 8 7 4 4 0 11-5 9-3 5-11 4-13-3z" fill="url(#pk)" stroke="#d79b3c" stroke-opacity="0.55" stroke-width="0.8"/><path d="M-3-1c2-3 6-3 7 0-1 3-5 4-7 0z" fill="#e9a53a" opacity="0.8"/><path d="M-6-5c2-4 6-5 8-3" stroke="#fff" stroke-width="1.6" fill="none" stroke-linecap="round" opacity="0.9"/></g>`;
const corn = ball('pk', '#fffdf2', '#ffeeb9', '#f0bf62');

/** The drawings, in a box of 64 by 64. */
export const art = {
  popcorn: `<defs>${corn}${grad('bk', '#ffffff', '#e9d9cc')}${grad('br', '#ff4a5c', '#a80f2b')}</defs>
${puff(20, 22, 0.95, 20)}${puff(44, 21, 0.95, 140)}${puff(32, 15, 1.05, 70)}${puff(26, 27, 0.9, 200)}${puff(39, 27, 0.95, 300)}${puff(53, 9, 0.6, 30)}${puff(11, 8, 0.5, 90)}
<path d="M14 27c6 3 30 3 36 0l-5 31c-5 2.500-21 2.500-26 0z" fill="url(#bk)"/><path d="M14 27c2 1 4 1.500 6.500 1.900L23.500 59.500c-1.800-.3-3.400-.8-4.500-1.500zM27.500 29.300c3 .2 6 .2 9 0l-1.200 30.500c-2.200.2-4.400.2-6.600 0zM43.500 28.900c2.500-.4 4.500-.9 6.500-1.900l-5 31c-1.100.7-2.700 1.200-4.500 1.500z" fill="url(#br)"/><path d="M14 27c6 3 30 3 36 0l-.5 3.200c-7 2.600-28 2.600-35 0z" fill="#000" opacity="0.14"/>`,
  tomato: `<defs>${ball('tm', '#ff9a78', '#ec2f26', '#8d0a12')}${grad('lf', '#7fd05a', '#1f7a35')}</defs>
<path d="M32 17c6-5 24-3 25 15 1 16-11 26-25 26S6 48 7 32c1-18 19-20 25-15z" fill="url(#tm)"/><path d="M12 31c1-8 6-12 12-12" stroke="#ffd9c9" stroke-width="3.600" fill="none" stroke-linecap="round" opacity="0.75"/><path d="M50 46c-4 5-9 8-15 8" stroke="#ff8a63" stroke-width="2" fill="none" stroke-linecap="round" opacity="0.45"/>
<path d="M32 19c-3 5-8 7-14 7 3-3 4-6 5-8-3 0-6 0-9-2 5-1 9-2 13-1 1-4 3-7 7-9l2 2c-2 2-3 4-3 7 5-2 11-2 16 1-4 2-8 2-11 2 2 3 5 5 8 6-6 2-11 0-14-5z" fill="url(#lf)" stroke="#14532a" stroke-width="0.8" stroke-linejoin="round"/>`,
  laugh: `<defs>${ball('mk', '#fff8e6', '#ffd978', '#c9821e')}${grad('rb', '#ff5468', '#9c1030')}</defs>
<path d="M10 22c-5 4-7 12-4 20M54 22c5 4 7 12 4 20" stroke="url(#rb)" stroke-width="4" fill="none" stroke-linecap="round"/><path d="M10 12c14 5 30 5 44 0 3 24-4 46-22 47C14 58 7 36 10 12z" fill="url(#mk)" stroke="#8f5510" stroke-width="1"/>
<path d="M17 29c1-6 10-6 11 0-3-2.500-8-2.500-11 0zM36 29c1-6 10-6 11 0-3-2.500-8-2.500-11 0z" fill="#3b1508"/><path d="M16 21c3-3 8-4 12-1M36 20c4-3 9-2 12 1" stroke="#8f5510" stroke-width="2" fill="none" stroke-linecap="round"/>
<path d="M17 36c9 4 21 4 30 0 0 11-6 18-15 18s-15-7-15-18z" fill="#4a0d14"/><path d="M19 38c8 3 18 3 26 0l-.7 3.600c-8 2.600-16.600 2.600-24.600 0z" fill="#fff"/><path d="M24 50c4-5 12-5 16 0-4 4-12 4-16 0z" fill="#ff5d6c"/><path d="M14 17c4 1.500 9 2.400 14 2.700" stroke="#fff" stroke-width="2" fill="none" stroke-linecap="round" opacity="0.7"/>`,
  gasp: `<defs>${ball('gl', '#ffffff', '#ffe27a', '#e28a17')}${grad('mt', '#e9dcb4', '#6f5522')}<radialGradient id="ga"><stop offset="0" stop-color="#ffd65c" stop-opacity="0.75"/><stop offset="1" stop-color="#ffb02e" stop-opacity="0"/></radialGradient></defs>
<circle cx="32" cy="27" r="27" fill="url(#ga)"/><path d="M32 7c12 0 19 8 19 18 0 8-5 11-7 18H20c-2-7-7-10-7-18C13 15 20 7 32 7z" fill="url(#gl)"/><path d="M19 23c1-6 5-9 10-10" stroke="#fff" stroke-width="3" fill="none" stroke-linecap="round" opacity="0.9"/>
<path d="M35 14 25 28h6l-3 13 12-17h-7z" fill="#5b2a04"/><path d="M21 44h22v5H21zM23 50.500h18v4.500H23z" fill="url(#mt)"/><path d="M27 56.500h10c-1 3-9 3-10 0z" fill="#4a3714"/>
<path d="M5 12l5 3M59 12l-5 3M2 29h5M62 29h-5" stroke="#ffe9a8" stroke-width="2.400" stroke-linecap="round"/>`,
  tears: `<defs>${grad('bx', '#6fd0ff', '#1f63c9')}${grad('bs', '#2f7fe0', '#153f93')}${grad('ts', '#ffffff', '#bcd3ec')}</defs>
<path d="M18 35c-3-10 1-19 7-29 3 4 6 4 9 2 3 4 7 4 11 1 4 9 5 18 1 26z" fill="url(#ts)"/><path d="M25 8c0 9-2 17 0 27M34 9c2 8 0 17-1 26M44 12c-3 7-1 15-2 22" stroke="#8fabcb" stroke-width="1.300" fill="none" opacity="0.7"/>
<path d="M6 33h52v23a3 3 0 0 1-3 3H9a3 3 0 0 1-3-3z" fill="url(#bs)"/><path d="M6 33 12 27h40l6 6z" fill="url(#bx)"/><path d="M17 33c4-4 26-4 30 0z" fill="#0c2a66"/><path d="M19 34c3-3 6-6 7-10 4 3 8 3 11 0 2 4 5 7 8 10z" fill="url(#ts)"/>
<path d="M32 40c3.500 5 5.500 7.500 5.500 10.300a5.500 5.500 0 0 1-11 0C26.500 47.500 28.500 45 32 40z" fill="#e5f6ff"/><path d="M29.300 50.500c.2 1.600 1.200 2.600 2.700 2.800" stroke="#6fbdf0" stroke-width="1.500" fill="none" stroke-linecap="round"/>`,
  bravo: `<defs>${ball('rs', '#ff8c9f', '#dc1f42', '#7a0722')}${grad('st', '#63b852', '#1b5e2c')}</defs>
<path d="M33 30C31 42 26 52 17 61" stroke="url(#st)" stroke-width="3.600" fill="none" stroke-linecap="round"/><path d="M29 44c6-6 13-6 19-2-5 5-13 6-19 2zM25 51c-7-1-11-5-12-11 7 0 11 4 12 11z" fill="url(#st)"/>
<path d="M19 15c-5 12 2 22 14 22s20-9 15-22c-3 2-6 2-8-1-4-5-9-5-13 0-2 3-5 3-8 1z" fill="url(#rs)"/><path d="M19 15c1 10 6 15 14 15s14-5 15-15c-6 1-9 5-15 5s-9-4-14-5z" fill="#ff5f7c" opacity="0.55"/><path d="M25 15c0-8 6-12 10-10 6 1 8 8 4 12-4 5-13 4-14-2z" fill="url(#rs)" stroke="#8d0c29" stroke-width="0.900"/><path d="M30 14c1-5 7-5 7-1 0 3-5 4-5 1" stroke="#ffc1cb" stroke-width="1.500" fill="none" stroke-linecap="round"/><path d="M22 22c1 4 3 7 6 9" stroke="#ffc1cb" stroke-width="1.700" fill="none" stroke-linecap="round" opacity="0.8"/>`,
  hush: `<defs>${grad('fl', '#5c6575', '#171b24', 'x1="0" y1="0" x2="1" y2="1"')}${grad('hd', '#f0b43c', '#8c5509')}<linearGradient id="bm" x1="0.2" y1="0.9" x2="0.9" y2="0.1"><stop offset="0" stop-color="#fff6c9"/><stop offset="1" stop-color="#ffe98f" stop-opacity="0.050"/></linearGradient></defs>
<path d="M27 27 37 37 63 21 43 1z" fill="url(#bm)"/><path d="M21 24 27 22 42 37 40 43z" fill="url(#hd)"/><path d="M26.500 22.500c5 3 11 9 15 15" stroke="#fffbe2" stroke-width="3" fill="none" stroke-linecap="round"/>
<path d="M21 24 40 43 34 45 11 62C7 63 1 57 2 53L19 30z" fill="url(#fl)"/><path d="M19 34 5 53" stroke="#a9b6c9" stroke-width="2" stroke-linecap="round" opacity="0.7"/><path d="M15 43l6 6" stroke="#f0b43c" stroke-width="3.400" stroke-linecap="round"/>`,
  puff1: `<defs>${corn}</defs>${puff(30, 33, 2.1, 0)}`,
  puff2: `<defs>${corn}</defs>${puff(24, 37, 1.5, 40)}${puff(39, 27, 1.5, 200)}`,
  puff3: `<defs>${corn}</defs>${puff(32, 22, 1.25, 10)}${puff(23, 38, 1.3, 130)}${puff(42, 39, 1.25, 260)}`,
  petal: `<defs>${grad('pt', '#ff7f95', '#a40f2f')}</defs><path d="M32 6c16 8 22 30 4 52C12 50 10 20 32 6z" fill="url(#pt)"/><path d="M32 12c-7 12-7 28 3 42" stroke="#ffc1cb" stroke-width="2" fill="none" opacity="0.55"/>`,
};
export type Sprite = keyof typeof art;

const ready = new Map<Sprite, HTMLImageElement>();
/** One as a picture to draw on a canvas. */
export function sprite(name: Sprite): HTMLImageElement {
  let i = ready.get(name);
  if (!i) {
    i = new Image(256, 256);
    i.src = `data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 64 64">${art[name]}</svg>`)}`;
    ready.set(name, i);
  }
  return i;
}
