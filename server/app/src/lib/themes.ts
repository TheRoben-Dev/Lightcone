// Lightcone's themes, ported one to one from the desktop app (src/Lightcone.App/Scripts/Ui/UiTheme.cs):
// same ids, names, palettes, corner styles and fonts.

export type Decor = 'none' | 'dots' | 'scanlines' | 'pixels';

export interface Theme {
  id: string;
  label: string;
  blurb: string;
  bg: string;
  panel: string;
  panelHi: string;
  line: string;
  accent: string;
  text: string;
  dim: string;
  good: string;
  warn: string;
  bad: string;
  info: string;
  shell: string;
  radius: number;
  chamfer?: boolean;
  hairline?: number;
  bevel?: number;
  font?: 'mono' | 'pixel' | 'chakra' | 'dossier';
  /** Text on the accent colour (buttons), when neither white nor the background reads well. */
  onAccent?: string;
  /** The one loud colour, for themes whose accent is a neutral. */
  signal?: string;
  upper?: boolean;
  decor?: Decor;
  glow: number;
  light?: boolean;
  wordmark: string;
}

const base = { info: '#5cc8e0', shell: '#2a303c', radius: 10, glow: 0.13, wordmark: 'LIGHTCONE' };

export const themes: Theme[] = [
  { ...base, id: 'lightcone', label: 'Lightcone', blurb: 'The default: a projector beam in a dark auditorium, drifting dust and velvet-red accents.',
    bg: '#070608', panel: '#141013', panelHi: '#1f181d', line: '#2e2228', accent: '#e0313f', text: '#f3ede4', dim: '#a0938c',
    good: '#5fcf8a', warn: '#f4b552', bad: '#ff5b5b', info: '#ffd9a0', shell: '#2a1d22', radius: 10, glow: 0.15 },
  { ...base, id: 'dark', label: 'Dark', blurb: 'Calm dark panels with a violet accent.',
    bg: '#0d0f14', panel: '#161a22', panelHi: '#1f2430', line: '#262c38', accent: '#7c6cff', text: '#e8eaf0', dim: '#8a91a3',
    good: '#4ccb8a', warn: '#f0b452', bad: '#ef6b6b' },
  { ...base, id: 'nightgrid', label: 'Nightgrid', blurb: 'Void black, dot grid, magenta highlights and chamfered corners.',
    bg: '#07080B', panel: '#0D0F14', panelHi: '#141821', line: '#1F2633', accent: '#FF2A6D', text: '#E6EDF3', dim: '#8B98A9',
    good: '#2BFF88', warn: '#FF9F1C', bad: '#FF003C', info: '#00E5FF', shell: '#151a22', chamfer: true, hairline: 1, font: 'mono', upper: true,
    decor: 'dots', glow: 0.06, wordmark: 'LIGHT·CONE' },
  { ...base, id: 'dossier', label: 'Dossier', blurb: 'Light, on record: ink-black neutrals, hairline frames with crosshairs, serif headlines, mono data and a dot-matrix photon field. Red only where it matters.',
    bg: '#050506', panel: '#0b0b0d', panelHi: '#131316', line: '#3a3a40', accent: '#eceae5', onAccent: '#050506', signal: '#e3263c', text: '#eceae5', dim: '#9a9893',
    good: '#eceae5', warn: '#e3263c', bad: '#e3263c', info: '#9a9893', shell: '#2a2a2f', radius: 0, hairline: 1, font: 'dossier', glow: 0, wordmark: 'Lightcone' },
  { ...base, id: 'terminal', label: 'Retro terminal', blurb: 'Phosphor green on black with CRT scanlines.',
    bg: '#050806', panel: '#0b120d', panelHi: '#122019', line: '#1d3a28', accent: '#3dff8f', text: '#c9ffdc', dim: '#5f9a76',
    good: '#3dff8f', warn: '#ffd166', bad: '#ff5f6d', shell: '#0e1912', radius: 3, font: 'mono', upper: true, decor: 'scanlines', glow: 0.07,
    wordmark: '> LIGHTCONE_' },
  { ...base, id: 'brick', label: '8-bit brick', blurb: 'Warm grey and black with a red accent, square corners and a chunky pixel font.',
    bg: '#1f1d1b', panel: '#34302c', panelHi: '#464039', line: '#0c0b0a', accent: '#e0353b', text: '#f3eee6', dim: '#a89f94',
    good: '#6cc04a', warn: '#f2b33d', bad: '#ff5a4c', shell: '#595249', radius: 0, hairline: 2, bevel: 4, font: 'pixel', upper: true, glow: 0.05 },
  { ...base, id: 'sixteen', label: '16-bit', blurb: 'Lavender and purple with rounded panels and colourful accents.',
    bg: '#221f35', panel: '#34304f', panelHi: '#443f66', line: '#575081', accent: '#b7a4ff', text: '#f3f0ff', dim: '#a9a3cc',
    good: '#5ccf7e', warn: '#f2c94c', bad: '#ec5a68', info: '#4f8ff0', shell: '#8e88ab', radius: 16, hairline: 1, glow: 0.16 },
  { ...base, id: 'pocket', label: 'Pocket LCD', blurb: 'Four shades of green on a pale screen, with a visible pixel grid.',
    bg: '#b9c47e', panel: '#a4b267', panelHi: '#c8d290', line: '#4f6233', accent: '#27391c', text: '#1c2914', dim: '#4a5e30',
    good: '#27391c', warn: '#5b4a14', bad: '#6b2714', info: '#27391c', shell: '#8f9e5a', radius: 0, hairline: 2, font: 'pixel', upper: true,
    decor: 'pixels', glow: 0, light: true },
  { ...base, id: 'cdera', label: 'CD era', blurb: 'Dark grey with blue and orange accents and raised, early-3D panels.',
    bg: '#17191e', panel: '#2a2d35', panelHi: '#363a44', line: '#4a505d', accent: '#3478f0', text: '#eef1f6', dim: '#9aa1ad',
    good: '#47c27a', warn: '#ff8a1f', bad: '#f0524f', info: '#ff8a1f', shell: '#3d414b', radius: 5, hairline: 1, bevel: 3, glow: 0.12 },
  { ...base, id: 'polygon', label: '32-bit 3D', blurb: 'Late-90s polygons: wobbly 3D shapes, dithered colour and fog.',
    bg: '#0b0c1d', panel: '#1a1c36', panelHi: '#272a50', line: '#3b4176', accent: '#ffc23d', text: '#eef0ff', dim: '#9095c4',
    good: '#5ce08c', warn: '#ff9a3d', bad: '#ff5a6a', info: '#4fc3ff', shell: '#6c6f80', radius: 3, hairline: 1, bevel: 3, font: 'chakra', upper: true, glow: 0 },
];

export const accentSwatches: { id: string; label: string; color: string }[] = [
  { id: 'gold', label: 'Gold', color: '#ffc23d' },
  { id: 'orange', label: 'Orange', color: '#ff8a3d' },
  { id: 'red', label: 'Red', color: '#ff5a6a' },
  { id: 'pink', label: 'Pink', color: '#ff5ab4' },
  { id: 'violet', label: 'Violet', color: '#9b7cff' },
  { id: 'blue', label: 'Blue', color: '#4f8ff0' },
  { id: 'cyan', label: 'Cyan', color: '#3fd6e6' },
  { id: 'green', label: 'Green', color: '#4fd88a' },
];

const pocketPalettes: { id: string; label: string; shades: string[] }[] = [
  { id: 'grey', label: 'Grey screen', shades: ['c4c7bd', 'aeb2a6', 'd2d5cb', '51554c', '2a2c28', '1e201c', '50544a', '9a9d93'] },
  { id: 'ice', label: 'Ice blue', shades: ['b8d4dc', '9cbcc8', 'cce2e8', '3c5c6c', '1c3440', '142630', '3e5e6c', '8aa8b4'] },
  { id: 'amber', label: 'Amber', shades: ['e0c890', 'c8ac70', 'ecd8a8', '6c4c1c', '3c2408', '2c1a06', '6a4a1e', 'b49660'] },
  { id: 'rose', label: 'Rose', shades: ['e4c0c8', 'cca4b0', 'f0d4da', '6c3448', '3c1424', '2c0e1a', '6c3a4c', 'b88c98'] },
];

export function swatchesFor(t: Theme) {
  return t.id === 'dossier' ? [] : t.id === 'pocket' ? pocketPalettes.map((p) => ({ id: p.id, label: p.label, color: '#' + p.shades[4] })) : accentSwatches;
}

/** Darkens a hex colour by a fraction (Godot's Color.Darkened). */
export function darken(hex: string, f: number) {
  const [r, g, b] = rgb(hex);
  return toHex(r * (1 - f), g * (1 - f), b * (1 - f));
}
export function lighten(hex: string, f: number) {
  const [r, g, b] = rgb(hex);
  return toHex(r + (255 - r) * f, g + (255 - g) * f, b + (255 - b) * f);
}
export function rgb(hex: string): [number, number, number] {
  const h = hex.replace('#', '');
  return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
}
function toHex(r: number, g: number, b: number) {
  return '#' + [r, g, b].map((v) => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0')).join('');
}

/** The theme with an accent swatch (or a Pocket palette) applied. */
export function withSwatch(t: Theme, id?: string | null): Theme {
  // Dossier has one accent, paper: a colour there would undo the theme.
  if (!id || t.id === 'dossier') return t;
  if (t.id === 'pocket') {
    const p = pocketPalettes.find((x) => x.id === id);
    if (!p) return t;
    const s = p.shades.map((x) => '#' + x);
    return { ...t, bg: s[0], panel: s[1], panelHi: s[2], line: s[3], accent: s[4], good: s[4], info: s[4], text: s[5], dim: s[6], shell: s[7] };
  }
  const sw = accentSwatches.find((x) => x.id === id);
  return sw ? { ...t, accent: t.light ? darken(sw.color, 0.62) : sw.color } : t;
}

export function findTheme(id?: string | null): Theme {
  return themes.find((t) => t.id === id) ?? themes[0];
}

/** Writes the theme as CSS variables on the document. */
export function applyTheme(t: Theme) {
  const r = document.documentElement;
  const set = (k: string, v: string) => r.style.setProperty(k, v);
  set('--bg', t.bg);
  set('--panel', t.panel);
  set('--panel-hi', t.panelHi);
  set('--line', t.line);
  set('--accent', t.accent);
  set('--accent-text', t.light ? t.accent : lighten(t.accent, 0.35));
  set('--accent-rgb', rgb(t.accent).join(','));
  // Channel triplets for browsers without color-mix() (TVs before ~2025): see colorMixFallback in vite.config.ts.
  for (const [k, v] of [['bg', t.bg], ['panel', t.panel], ['panel-hi', t.panelHi], ['line', t.line], ['text', t.text], ['dim', t.dim], ['bad', t.bad]] as const) {
    set(`--${k}-rgb`, rgb(v).join(','));
  }
  set('--text', t.text);
  set('--dim', t.dim);
  set('--good', t.good);
  set('--warn', t.warn);
  set('--bad', t.bad);
  set('--info', t.info);
  set('--shell', t.shell);
  set('--bright', t.light ? t.text : '#ffffff');
  set('--on-accent', t.onAccent ?? (t.light ? t.bg : '#ffffff'));
  set('--signal', t.signal ?? t.accent);
  set('--radius', `${t.radius}px`);
  set('--radius-lg', `${Math.min(t.radius * 1.6, 22)}px`);
  set('--hairline', `${t.hairline ?? 0}px`);
  set('--bevel', `${t.bevel ?? 0}px`);
  set('--glow', String(t.glow));
  set('--case', t.upper ? 'uppercase' : 'none');
  set('--tracking', t.upper ? '0.04em' : '0');
  set(
    '--font',
    t.font === 'mono'
      ? '"JetBrains Mono", "SF Mono", ui-monospace, Menlo, monospace'
      : t.font === 'pixel'
        ? '"Pixelify Sans", ui-monospace, monospace'
        : t.font === 'chakra'
          ? '"Chakra Petch", system-ui, sans-serif'
          : t.font === 'dossier'
            ? 'Inter, system-ui, sans-serif'
          : '-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI", Inter, Roboto, system-ui, sans-serif',
  );
  r.dataset.theme = t.id;
  r.dataset.chamfer = t.chamfer ? '1' : '0';
  r.dataset.decor = t.decor ?? 'none';
  r.dataset.light = t.light ? '1' : '0';
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', t.bg);
}

/** A stable colour per title for generated posters (the desktop's tile colours). */
export function tileColor(title: string, t: Theme): string {
  let h = 0;
  for (let i = 0; i < title.length; i++) h = (h * 31 + title.charCodeAt(i)) >>> 0;
  const spans: Record<string, [number, number, number, number]> = {
    lightcone: [0.42, 0.26, 340, 60], nightgrid: [0.35, 0.14, 0, 360], dossier: [0.04, 0.09, 20, 30], terminal: [0.55, 0.18, 130, 40], brick: [0.55, 0.42, 0, 360],
    sixteen: [0.5, 0.48, 0, 360], pocket: [0.45, 0.42, 70, 25], cdera: [0.5, 0.36, 0, 360], polygon: [0.55, 0.42, 0, 360],
  };
  const [s, v, from, span] = spans[t.id] ?? [0.45, 0.3, 0, 360];
  const hue = (from + (h % 1000) / 1000 * span) % 360;
  return hsv(hue, s, v);
}

function hsv(h: number, s: number, v: number) {
  const f = (n: number) => {
    const k = (n + h / 60) % 6;
    return v - v * s * Math.max(0, Math.min(k, 4 - k, 1));
  };
  return toHex(f(5) * 255, f(3) * 255, f(1) * 255);
}
