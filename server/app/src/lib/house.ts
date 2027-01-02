// The audience of a watch party, over the film: what people throw, and what the whole house does when enough of
// them do the same. It only runs while something is in the air. The same throw looks the same on everyone's
// screen, as it comes with its own number to draw the chances from. How things look is in houseFx.ts.
import { boom, bravo, chances, gasp, hush, laugh, popcorn, Stage, tears, tomato, type Act, type Film } from './houseFx';
import popcornPic from '../assets/house/popcorn.webp';
import tomatoPic from '../assets/house/tomato.webp';
import laughPic from '../assets/house/laugh.webp';
import gaspPic from '../assets/house/gasp.webp';
import tearsPic from '../assets/house/tears.webp';
import bravoPic from '../assets/house/bravo.webp';
import hushPic from '../assets/house/hush.webp';
import boomPic from '../assets/house/boom.webp';

/** In the order of the buttons, and of Shift and a number. */
export const KINDS = ['popcorn', 'tomato', 'laugh', 'gasp', 'tears', 'bravo', 'hush', 'boom'] as const;
export type Throw = (typeof KINDS)[number];
export const names: Record<Throw, string> = {
  popcorn: 'Throw popcorn', tomato: 'Throw a tomato', laugh: 'Laugh out loud', gasp: 'Can’t believe it', tears: 'Cry a river', bravo: 'Roses and applause', hush: 'Shh!', boom: 'Blow up the screen',
};
export const pictures: Record<Throw, string> = { popcorn: popcornPic, tomato: tomatoPic, laugh: laughPic, gasp: gaspPic, tears: tearsPic, bravo: bravoPic, hush: hushPic, boom: boomPic };

/** One drawing, in milliseconds. */
const DRAWING = 1000 / 24;

/** What the whole house does: when each part starts (seconds), and the part. */
const together: Record<Throw, (seed: number, s: Stage) => [number, () => Act][]> = {
  popcorn: (q, s) => Array.from({ length: 6 }, (_, i) => [i * 0.24, () => popcorn(q + i, s, i === 3 ? 1.5 : 1.1)]),
  tomato: (q, s) => Array.from({ length: 8 }, (_, i) => [i < 7 ? i * 0.17 : 1.5, () => tomato(q + i, s, i < 7 ? 0.85 : 2)]),
  laugh: (q, s) => [0, 0.2, 0.45, 0.7].map((t, i) => [t, () => laugh(q + i, s, [1.35, 0.8, 0.95, 0.8][i], [0.5, 0.2, 0.8, 0.35][i])]),
  gasp: (q, s) => [[0, () => gasp(q, s, 1.45)]],
  tears: (q, s) => [[0, () => tears(q, s, 1.35, true)]],
  bravo: (q, s) => [[0, () => bravo(q, s, 1.1, true)]],
  hush: (q, s) => [[0, () => hush(q, s, 1.15, true)]],
  boom: (q, s) => [[0, () => boom(q, s)]],
};
const alone: Record<Throw, (seed: number, s: Stage) => Act> = { popcorn, tomato, laugh, gasp, tears, bravo, hush, boom };

export class House {
  private stage: Stage | null = null;
  private frame = 0;
  private last = 0;
  private late: { at: number; make: () => Act }[] = [];
  /** Throws if this browser can't draw it. */
  constructor(private canvas: HTMLCanvasElement) {
    this.stage = new Stage(canvas);
    this.stage.film = () => this.film();
  }

  private get video() { return this.canvas.parentElement?.querySelector('video') ?? null; }
  /** Where the picture itself is, without the black beside it. */
  private film(): Film | null {
    const v = this.video;
    if (!v?.videoWidth) return null;
    const a = this.canvas.getBoundingClientRect(), b = v.getBoundingClientRect(), fill = getComputedStyle(v).objectFit === 'cover';
    const k = (fill ? Math.max : Math.min)(b.width / v.videoWidth, b.height / v.videoHeight), w = v.videoWidth * k, h = v.videoHeight * k;
    return { el: v, x: b.left - a.left + (b.width - w) / 2, y: b.top - a.top + (b.height - h) / 2, w, h };
  }

  add(kind: Throw, seed: number, big: boolean) {
    const s = this.stage;
    if (!s || !alone[kind]) return;
    s.measure();
    const now = performance.now();
    // A hand that won't stop doesn't slow the film down.
    if (s.acts.length + this.late.length > 14) return;
    if (big) this.late.push(...together[kind](seed, s).map(([t, make]) => ({ at: now + t * 1000, make })));
    else this.late.push({ at: now, make: () => alone[kind](seed, s) });
    if (!this.frame) {
      this.last = now - DRAWING;
      this.frame = requestAnimationFrame(this.paint);
    }
  }

  private paint = () => {
    const s = this.stage!, now = performance.now(), gone = now - this.last;
    if (gone >= DRAWING - 2) {
      for (const l of this.late.filter((l) => l.at <= now)) s.play(l.make());
      this.late = this.late.filter((l) => l.at > now);
      // After a hole (another tab, a slow moment) it goes on where it was.
      const time = Math.min(gone, 90) / 1000, n = Math.max(1, Math.round(time * 120));
      for (let i = 0; i < n; i++) s.step(time / n);
      // No sharper than the eye can tell, and never more than a good HD picture.
      s.paint(Math.min(devicePixelRatio || 1, 1.5, 1600 / Math.max(1, this.canvas.clientWidth)));
      this.shake(s.kick, now);
      this.last = now;
    }
    if (s.busy || this.late.length) this.frame = requestAnimationFrame(this.paint);
    else {
      this.frame = 0;
      this.shake(0, 0);
    }
  };
  /** The film jumps when something hits it. */
  private shake(kick: number, now: number) {
    const v = this.video;
    if (!v) return;
    const u = this.stage?.u ?? 1, on = kick > 0.02;
    v.style.translate = on ? `${Math.sin(now * 0.157) * kick * 11 * u}px ${Math.cos(now * 0.201) * kick * 9 * u}px` : '';
    v.style.scale = on ? String(1 + kick * 0.012) : '';
  }

  stop() {
    cancelAnimationFrame(this.frame);
    this.frame = 0;
    this.late = [];
    this.shake(0, 0);
    this.stage?.end();
    this.stage = null;
  }
}
// The same chances decide where the name goes.
export const placeOf = (seed: number) => chances(seed ^ 0x2f6b)(0.14, 0.86);
