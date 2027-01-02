// The audience of a watch party, over the film: what people throw, and what the whole house does when enough of
// them do the same. Everything is drawn on one canvas that only runs while something is in the air. The same
// throw looks the same on everyone's screen, as it comes with its own number to draw the chances from.
import { sprite, type Sprite, type Throw } from './houseArt';
import { still } from './motion';

type Ctx = CanvasRenderingContext2D;
/** `t`: seconds since it began. `u`: what one point of a 900 wide screen is here. */
interface Act { kind: Throw; who: string; at: number; x: number; life: number; big: boolean; draw: (c: Ctx, t: number, w: number, h: number, u: number) => void }

const TAU = Math.PI * 2;
const clamp = (v: number, a = 0, b = 1) => Math.max(a, Math.min(b, v));
const out = (v: number) => 1 - (1 - clamp(v)) ** 3;
const soft = (v: number) => { v = clamp(v); return v * v * (3 - 2 * v); };
/** Arrives a little too far, and settles. */
const spring = (v: number) => (v <= 0 ? 0 : 1 - Math.exp(-7 * v) * Math.cos(11 * v));
function chances(seed: number) {
  let a = seed >>> 0;
  const next = () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  return (lo: number, hi: number) => lo + next() * (hi - lo);
}
type Rnd = ReturnType<typeof chances>;

function stamp(c: Ctx, name: Sprite, x: number, y: number, size: number, turn = 0, alpha = 1, flatX = 1, flatY = 1) {
  const i = sprite(name);
  if (!i.complete || !i.naturalWidth || alpha <= 0) return;
  c.save();
  c.globalAlpha *= alpha;
  c.translate(x, y);
  c.rotate(turn);
  c.scale(flatX, flatY);
  c.drawImage(i, -size / 2, -size / 2, size, size);
  c.restore();
}

// ---- popcorn: a handful out of the dark, or the whole bucket

function popcorn(r: Rnd, x: number, big: boolean) {
  const bits = Array.from({ length: big ? 110 : 17 }, (_, i) => {
    const near = r(0.55, 1.35);
    return { of: (['puff1', 'puff2', 'puff3'] as const)[i % 3], near, size: 30 * near, peak: r(0.3, 0.92), side: r(-0.24, 0.24), turn: r(0, TAU), spin: r(-7, 7), late: big ? r(0.55, 2.5) : r(0, 0.14), from: r(-1, 1) };
  });
  return {
    life: big ? 4.6 : 2.5,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      const G = 1.9 * h;
      // The bucket swings in from above and tips over.
      const tip = big ? soft((t - 0.25) / 0.6) * 2.35 : 0, bx = (x < 0.5 ? 0.3 : 0.7) * w, by = 70 * u, way = x < 0.5 ? 1 : -1;
      for (const b of bits) {
        const a = t - b.late;
        if (a < 0) continue;
        let px: number, py: number;
        if (big) {
          px = bx + way * (70 * u + a * (0.05 + b.peak * 0.33) * w) + b.from * 80 * u;
          py = by + 50 * u + b.from * 16 * u + 0.5 * G * 0.62 * a * a;
        } else {
          const v = Math.sqrt(2 * G * b.peak * h);
          px = x * w + b.from * 24 * u + b.side * w * a;
          py = h + 20 * u - v * a + 0.5 * G * a * a;
        }
        if (py > h + 50 * u) continue;
        stamp(c, b.of, px, py, b.size * u, b.turn + b.spin * a, clamp(0.55 + b.near * 0.4));
      }
      if (big) {
        const gone = soft((t - 2.9) / 0.5), y = by - (1 - spring(t * 1.3)) * 260 * u - gone * 300 * u;
        stamp(c, 'popcorn', bx, y, 210 * u, way * (tip + Math.sin(t * 16) * 0.05 * (tip > 1 ? 1 : 0)));
      }
    },
  };
}

// ---- tomato: thrown at the screen, where it sticks for a moment and slides down

interface Splat { edge: number[]; arms: { a: number; d: number; s: number }[]; drops: { a: number; d: number; s: number }[]; runs: { x: number; l: number; s: number }[]; seeds: { a: number; d: number; t: number }[] }
function splat(r: Rnd): Splat {
  return {
    edge: Array.from({ length: 11 }, () => r(0.78, 1.02)),
    arms: Array.from({ length: 13 }, (_, i) => ({ a: (i + r(-0.42, 0.42)) * (TAU / 13), d: r(0, 1) < 0.35 ? r(1.35, 2.1) : r(0.9, 1.15), s: r(0.04, 0.1) })),
    drops: Array.from({ length: 15 }, () => ({ a: r(0, TAU), d: r(1.5, 2.8), s: r(0.04, 0.15) })),
    runs: Array.from({ length: 5 }, (_, i) => ({ x: -0.66 + i * 0.33 + r(-0.1, 0.1), l: r(0.5, 2.3), s: r(0.07, 0.14) })),
    seeds: Array.from({ length: 13 }, () => ({ a: r(0, TAU), d: r(0.15, 0.68), t: r(0, TAU) })),
  };
}
function drawSplat(c: Ctx, s: Splat, x: number, y: number, size: number, t: number, alpha: number) {
  const grown = spring(t * 2.6), slide = soft(t / 3.4) * size * 0.34;
  c.save();
  c.globalAlpha *= alpha;
  c.translate(x, y + slide);
  const red = c.createRadialGradient(-size * 0.2, -size * 0.25, size * 0.05, 0, 0, size * 1.45);
  red.addColorStop(0, '#ff6a4d'); red.addColorStop(0.45, '#dd2219'); red.addColorStop(1, '#96090f');
  c.fillStyle = red;
  // What flew off.
  for (const d of s.drops) {
    const go = out(t / 0.32), px = Math.cos(d.a) * d.d * size * go, py = Math.sin(d.a) * d.d * size * go * 0.85 + t * t * 14 * (size / 60);
    c.beginPath();
    c.ellipse(px, py, d.s * size * (1 + (1 - go) * 2.4), d.s * size, d.a, 0, TAU);
    c.fill();
  }
  // Juice running down.
  for (const d of s.runs) {
    const l = d.l * size * out((t - 0.25) / 2.6), px = d.x * size, wd = d.s * size;
    if (l <= 0) continue;
    c.beginPath();
    c.moveTo(px - wd * 1.5, 0);
    c.quadraticCurveTo(px - wd * 0.5, size * 0.5, px - wd * 0.55, size * 0.5 + l);
    c.arc(px, size * 0.5 + l, wd * 0.95, Math.PI, 0, true);
    c.quadraticCurveTo(px + wd * 0.5, size * 0.5, px + wd * 1.5, 0);
    c.fill();
    c.fillStyle = 'rgba(255,214,196,0.55)';
    c.beginPath(); c.ellipse(px - wd * 0.3, size * 0.5 + l, wd * 0.2, wd * 0.42, 0.3, 0, TAU); c.fill();
    c.fillStyle = red;
  }
  // The splash itself: a soft blot, and arms of different lengths that end in a drop.
  const blot = () => {
    const n = s.edge.length, at = (i: number) => { const e = s.edge[(i + n) % n] * size * grown, a = (i / n) * TAU; return [Math.cos(a) * e, Math.sin(a) * e * 0.9]; };
    c.beginPath();
    const [zx, zy] = at(-1), [fx, fy] = at(0);
    c.moveTo((zx + fx) / 2, (zy + fy) / 2);
    for (let i = 0; i < n; i++) {
      const [ax, ay] = at(i), [bx, by] = at(i + 1);
      c.quadraticCurveTo(ax, ay, (ax + bx) / 2, (ay + by) / 2);
    }
    c.fill();
    for (const a of s.arms) {
      const ex = Math.cos(a.a), ey = Math.sin(a.a) * 0.9, d = a.d * size * grown, wd = a.s * size, nx = -ey, ny = ex;
      c.beginPath();
      c.moveTo(ex * size * 0.7 * grown + nx * wd * 2.6, ey * size * 0.7 * grown + ny * wd * 2.6);
      c.quadraticCurveTo(ex * size * 0.95 * grown + nx * wd * 0.5, ey * size * 0.95 * grown + ny * wd * 0.5, ex * d + nx * wd * 0.6, ey * d + ny * wd * 0.6);
      c.lineTo(ex * d - nx * wd * 0.6, ey * d - ny * wd * 0.6);
      c.quadraticCurveTo(ex * size * 0.95 * grown - nx * wd * 0.5, ey * size * 0.95 * grown - ny * wd * 0.5, ex * size * 0.7 * grown - nx * wd * 2.6, ey * size * 0.7 * grown - ny * wd * 2.6);
      c.fill();
      c.beginPath(); c.arc(ex * d, ey * d, wd, 0, TAU); c.fill();
    }
  };
  c.save();
  c.translate(0, size * 0.07);
  c.fillStyle = 'rgba(40,0,4,0.5)';
  blot();
  c.restore();
  c.fillStyle = red;
  blot();
  // Flesh, seeds and wet light.
  const flesh = c.createRadialGradient(0, 0, 0, 0, 0, size * 0.75 * Math.max(0.01, grown));
  flesh.addColorStop(0, 'rgba(255,148,96,0.95)'); flesh.addColorStop(0.6, 'rgba(244,72,44,0.7)'); flesh.addColorStop(1, 'rgba(220,34,25,0)');
  c.fillStyle = flesh;
  c.beginPath(); c.arc(0, 0, size * 0.75 * grown, 0, TAU); c.fill();
  c.fillStyle = '#ffe2a0';
  for (const d of s.seeds) { c.beginPath(); c.ellipse(Math.cos(d.a) * d.d * size * grown, Math.sin(d.a) * d.d * size * 0.9 * grown, size * 0.065, size * 0.035, d.t, 0, TAU); c.fill(); }
  c.strokeStyle = 'rgba(255,236,226,0.75)'; c.lineWidth = size * 0.075; c.lineCap = 'round';
  c.beginPath(); c.arc(0, 0, size * 0.66 * grown, -2.75, -1.95); c.stroke();
  c.beginPath(); c.arc(0, 0, size * 0.66 * grown, -1.72, -1.62); c.stroke();
  c.restore();
}
function tomato(r: Rnd, x: number, big: boolean) {
  const all = Array.from({ length: big ? 9 : 1 }, (_, i) => {
    const giant = big && i === 8;
    return { giant, x: giant ? 0.5 : clamp(x + (big ? r(-0.42, 0.42) : r(-0.22, 0.22)), 0.14, 0.86), y: giant ? 0.42 : r(0.16, 0.58), from: big ? r(0.05, 0.95) : x, late: giant ? 1.45 : big ? i * 0.16 : 0, size: giant ? 190 : r(50, 66), spin: r(5, 11) * (r(0, 1) < 0.5 ? -1 : 1), s: splat(r), fly: giant ? 0.75 : 0.56 };
  });
  return {
    life: big ? 4.6 : 3.7,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      for (const b of all) {
        const a = t - b.late;
        if (a < 0) continue;
        const size = b.size * u;
        if (a < b.fly) {
          // Away from us and into the screen: it gets smaller, in an arc.
          for (let g = 3; g >= 0; g--) {
            const q = clamp(a / b.fly - g * 0.035), px = (b.from + (b.x - b.from) * q) * w, py = h * 1.08 + (b.y * h - h * 1.08) * q - Math.sin(q * Math.PI) * 0.2 * h;
            stamp(c, 'tomato', px, py, size * (3.1 - 1.55 * out(q)), b.spin * a, g ? 0.1 : 1);
          }
        } else {
          const s = a - b.fly;
          drawSplat(c, b.s, b.x * w, b.y * h, size, s, 1 - soft((s - (b.giant ? 1.5 : big ? 2 : 2.2)) / 0.8));
        }
      }
    },
  };
}

// ---- the audience itself: the backs of heads in front of the picture

function head(c: Ctx, x: number, h: number, u: number, size: number, hair: number, lean: number, rise: number, hands = 0) {
  const s = size * u, y = h + s * 0.95 - rise * s * 1.5;
  c.save();
  c.translate(x, y);
  c.rotate(lean);
  const body = c.createLinearGradient(0, -s * 0.9, 0, s);
  body.addColorStop(0, '#231a2b'); body.addColorStop(1, '#08060b');
  c.fillStyle = body;
  c.strokeStyle = 'rgba(255,222,170,0.5)'; c.lineWidth = Math.max(1, s * 0.035);
  if (hands > 0) {
    const gap = 0.13 + 0.32 * Math.abs(Math.sin(hands));
    c.lineCap = 'round';
    for (const side of [-1, 1]) {
      c.save();
      c.translate(side * s * gap, -s * 1.3);
      c.rotate(side * -0.16);
      c.scale(side, 1);
      // First a little wider in the light of the screen, then the hand itself.
      for (const [edge, tint] of [[0.07, 'rgba(255,222,170,0.5)'], [0, '#1b1422']] as const) {
        c.strokeStyle = tint;
        const line = (x0: number, y0: number, x1: number, y1: number, thick: number) => { c.lineWidth = s * (thick + edge); c.beginPath(); c.moveTo(x0 * s, y0 * s); c.lineTo(x1 * s, y1 * s); c.stroke(); };
        line(0.12, 1.5, 0.02, 0.2, 0.25);
        line(0, 0.06, 0, -0.1, 0.33);
        line(-0.11, -0.1, -0.15, -0.42, 0.1);
        line(-0.035, -0.14, -0.045, -0.52, 0.1);
        line(0.04, -0.14, 0.06, -0.5, 0.1);
        line(0.115, -0.1, 0.16, -0.38, 0.095);
        line(-0.1, 0.08, -0.27, -0.14, 0.11);
      }
      c.restore();
    }
    c.strokeStyle = 'rgba(255,222,170,0.5)'; c.lineWidth = Math.max(1, s * 0.035);
  }
  // Shoulders, neck, head, hair.
  c.beginPath(); c.moveTo(-s * 1.05, s * 1.2); c.quadraticCurveTo(-s, s * 0.32, -s * 0.26, s * 0.2); c.lineTo(s * 0.26, s * 0.2); c.quadraticCurveTo(s, s * 0.32, s * 1.05, s * 1.2); c.fill(); c.stroke();
  c.beginPath(); c.ellipse(0, -s * 0.22, s * 0.43, s * 0.52, 0, 0, TAU); c.fill(); c.stroke();
  c.beginPath();
  if (hair === 0) c.ellipse(0, -s * 0.84, s * 0.2, s * 0.19, 0, 0, TAU);
  else if (hair === 1) c.ellipse(0, -s * 0.34, s * 0.6, s * 0.58, 0, 0, TAU);
  else if (hair === 2) { c.moveTo(-s * 0.47, -s * 0.3); c.quadraticCurveTo(-s * 0.4, -s * 0.86, 0, -s * 0.82); c.quadraticCurveTo(s * 0.4, -s * 0.86, s * 0.47, -s * 0.3); c.lineTo(s * 0.52, s * 0.42); c.lineTo(-s * 0.52, s * 0.42); }
  else { c.moveTo(-s * 0.46, -s * 0.42); c.quadraticCurveTo(0, -s * 1.04, s * 0.46, -s * 0.42); c.lineTo(s * 0.7, -s * 0.38); c.lineTo(-s * 0.46, -s * 0.3); }
  c.fill(); c.stroke();
  c.restore();
}
const row = (r: Rnd, x: number, big: boolean) => Array.from({ length: big ? 9 : 3 }, (_, i) => ({ x: big ? (i + 0.5) / 9 + r(-0.02, 0.02) : clamp(x + (i - 1) * 0.1, 0.06, 0.94), hair: Math.floor(r(0, 4)), size: r(50, 62), late: r(0, 0.3), beat: r(11, 15), off: r(0, TAU) }));
const upDown = (t: number, life: number) => spring(t * 1.5) * (1 - soft((t - life + 0.55) / 0.5));

// ---- laugh: the row in front rocks, and it comes out in letters

let letters = '';
function word(c: Ctx, text: string, x: number, y: number, size: number, turn: number, alpha: number, top: string, low: string, side: string) {
  letters ||= getComputedStyle(document.body).fontFamily;
  c.save();
  c.globalAlpha *= alpha;
  c.translate(x, y);
  c.rotate(turn);
  c.font = `900 ${size}px ${letters}`;
  c.textAlign = 'center';
  c.textBaseline = 'middle';
  c.lineJoin = 'round';
  // Thick letters, like the ones on a cinema's front.
  c.fillStyle = side;
  for (let d = Math.ceil(size * 0.13); d > 0; d -= Math.max(1, size * 0.025)) c.fillText(text, d * 0.55, d);
  c.strokeStyle = 'rgba(40,8,12,0.55)'; c.lineWidth = size * 0.05;
  c.strokeText(text, 0, 0);
  const g = c.createLinearGradient(0, -size * 0.4, 0, size * 0.4);
  g.addColorStop(0, top); g.addColorStop(1, low);
  c.fillStyle = g;
  c.fillText(text, 0, 0);
  c.restore();
}
function laugh(r: Rnd, x: number, big: boolean) {
  const heads = row(r, x, big);
  const has = Array.from({ length: big ? 15 : 4 }, (_, i) => ({ x: big ? r(0.05, 0.95) : clamp(x + (i - 1.5) * 0.075 + r(-0.02, 0.02), 0.07, 0.93), peak: r(0.22, big ? 0.72 : 0.5), late: 0.12 + i * (big ? 0.13 : 0.17), size: r(42, 64), turn: r(-0.34, 0.34), he: r(0, 1) < 0.18 }));
  const life = big ? 4 : 2.7;
  return {
    life,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      for (const a of has) {
        const q = (t - a.late) / 1.25;
        if (q <= 0 || q >= 1) continue;
        // Up like something thrown, a wobble at the top, and gone.
        word(c, a.he ? 'HE' : 'HA', a.x * w, h - 30 * u - a.peak * h * out(q * 1.5), a.size * u * spring(q * 2.2), a.turn + Math.sin(t * 15 + a.x * 30) * 0.09, 1 - soft((q - 0.68) / 0.32), '#fff6c8', '#ffb627', '#a3152f');
      }
      if (big) word(c, 'HA HA HA!', w / 2, h * 0.4 + Math.sin(t * 13) * 7 * u, 150 * u * spring((t - 0.9) * 1.5), Math.sin(t * 9) * 0.03, 1 - soft((t - 3.1) / 0.5), '#fff6c8', '#ffb627', '#a3152f');
      for (const p of heads) head(c, p.x * w, h, u, p.size, p.hair, Math.sin(t * p.beat + p.off) * 0.1, upDown(t - p.late * 0.5, life) * (0.86 + 0.14 * Math.abs(Math.sin(t * p.beat * 0.9 + p.off))));
    },
  };
}

// ---- gasp: the lights flicker, and eyes go wide in the dark

function gasp(r: Rnd, x: number, big: boolean) {
  const eyes = Array.from({ length: big ? 11 : 2 }, (_, i) => ({ x: big ? (i + 0.5) / 11 + r(-0.012, 0.012) : clamp(x + (i - 0.5) * 0.13, 0.08, 0.92), y: big ? 0.7 + (i % 3) * 0.1 + r(-0.025, 0.025) : r(0.84, 0.9), size: r(15, 23), late: r(0, 0.3), blink: r(1.1, 2.2), look: r(-1, 1) }));
  const corns = popcorn(r, x, false), life = big ? 4.2 : 2.6;
  return {
    life,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      // Two slow dips and then out: never a flash, which some people can't take.
      const dark = (big ? 0.84 : 0.6) * clamp(0.55 * soft(t / 0.16) * (1 - soft((t - 0.24) / 0.22)) + soft((t - 0.5) / 0.28)) * (1 - soft((t - life + 0.75) / 0.7));
      c.save();
      const d = c.createRadialGradient(w / 2, h * 0.42, 0, w / 2, h * 0.42, Math.hypot(w, h) * 0.62);
      d.addColorStop(0, `rgba(4,3,10,${dark * 0.62})`); d.addColorStop(1, `rgba(4,3,10,${Math.min(0.97, dark * 1.25)})`);
      c.fillStyle = d;
      c.fillRect(0, 0, w, h);
      // The lamps on the walls sputter as they go.
      const lamp = clamp(1 - soft((t - 0.5) / 0.35)) * (0.72 + 0.28 * Math.sin(t * 15)) * clamp(t / 0.1);
      c.globalCompositeOperation = 'lighter';
      for (const side of [0, 1]) {
        const lx = side * w, ly = h * 0.24, g = c.createRadialGradient(lx, ly, 0, lx, ly, 230 * u);
        g.addColorStop(0, `rgba(255,196,96,${0.75 * lamp})`); g.addColorStop(0.3, `rgba(255,150,50,${0.26 * lamp})`); g.addColorStop(1, 'rgba(255,140,40,0)');
        c.fillStyle = g;
        c.fillRect(side ? w - 230 * u : 0, ly - 230 * u, 230 * u, 460 * u);
      }
      c.restore();
      // Somebody jumped with a full bucket in their lap.
      if (t > 0.45) corns.draw(c, t - 0.45, w, h, u);
      for (const e of eyes) {
        const a = t - 0.62 - e.late;
        const gone = 1 - soft((t - life + 0.7) / 0.35);
        if (a <= 0 || gone <= 0) continue;
        const s = e.size * u * spring(a * 2), shut = Math.abs(a - e.blink) < 0.09 || Math.abs(a - e.blink - 0.26) < 0.07 ? 0.08 : 1;
        for (const k of [-1, 1]) {
          const ex = e.x * w + k * s * 1.12, ey = e.y * h;
          c.save();
          c.globalAlpha = gone;
          c.translate(ex, ey);
          c.scale(1, 1.16 * shut);
          const white = c.createRadialGradient(-s * 0.2, -s * 0.3, 0, 0, 0, s);
          white.addColorStop(0, '#ffffff'); white.addColorStop(1, '#cfd6ea');
          c.fillStyle = white;
          c.beginPath(); c.arc(0, 0, s, 0, TAU); c.fill();
          const px = Math.sin(a * 2.3 + e.look * 3) * s * 0.28;
          c.fillStyle = '#0c0a14';
          c.beginPath(); c.arc(px, -s * 0.12, s * 0.36, 0, TAU); c.fill();
          c.fillStyle = '#fff';
          c.beginPath(); c.arc(px - s * 0.12, -s * 0.25, s * 0.11, 0, TAU); c.fill();
          c.restore();
        }
      }
    },
  };
}

// ---- tears: tissues go round, and with enough of them the front row floods

function tears(r: Rnd, x: number, big: boolean) {
  const sheets = Array.from({ length: big ? 30 : 5 }, (_, i) => ({ x: big ? r(0.02, 0.98) : clamp(x + (i - 2) * 0.07 + r(-0.03, 0.03), 0.06, 0.94), peak: r(0.45, 0.9), late: big ? r(0, 1.6) : i * 0.14, size: r(34, 52), sway: r(0, TAU), turn: r(-0.5, 0.5), wide: r(0.04, 0.09) }));
  const drops = Array.from({ length: big ? 46 : 9 }, () => ({ x: big ? r(0, 1) : clamp(x + r(-0.16, 0.16), 0.02, 0.98), late: r(0.1, big ? 2.4 : 1.2), size: r(6, 12), top: r(-0.05, 0.3) }));
  const life = big ? 5.2 : 3.6;
  return {
    life,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      const level = big ? 0.17 * h * soft((t - 0.9) / 1.5) * (1 - soft((t - 4.2) / 0.9)) : 0;
      for (const d of drops) {
        const a = t - d.late, y = d.top * h + 0.5 * 1.1 * h * a * a, s = d.size * u;
        if (a < 0 || y > h - level) continue;
        c.save();
        c.globalAlpha = clamp(a * 6) * 0.9;
        c.translate(d.x * w, y);
        const g = c.createLinearGradient(0, -s * 1.6, 0, s);
        g.addColorStop(0, '#eaf8ff'); g.addColorStop(1, '#4aa8f0');
        c.fillStyle = g;
        c.beginPath(); c.moveTo(0, -s * 1.7); c.bezierCurveTo(s * 0.5, -s * 0.7, s, -s * 0.1, s * 0.9, s * 0.35); c.arc(0, s * 0.3, s * 0.9, 0, Math.PI); c.bezierCurveTo(-s, -s * 0.1, -s * 0.5, -s * 0.7, 0, -s * 1.7); c.fill();
        c.fillStyle = 'rgba(255,255,255,0.85)';
        c.beginPath(); c.ellipse(-s * 0.35, s * 0.25, s * 0.16, s * 0.32, 0.3, 0, TAU); c.fill();
        c.restore();
      }
      for (const b of sheets) {
        const a = t - b.late;
        if (a < 0) continue;
        // Pulled up quickly, and down again as slowly as paper falls.
        const up = out(a / 0.6), fall = Math.max(0, a - 0.5), s = b.size * u, swing = Math.sin(a * 2.7 + b.sway);
        const px = b.x * w + swing * b.wide * w * clamp(fall), py = h + s - up * b.peak * h + fall * fall * 0.035 * h + fall * (0.16 + 0.05 * Math.abs(swing)) * h;
        if (py > h - level * 0.8 + s * 1.5 && a > 0.6) continue;
        c.save();
        c.globalAlpha = 1 - soft((t - life + 0.6) / 0.55);
        c.translate(px, py);
        c.rotate(b.turn + Math.cos(a * 2.7 + b.sway) * 0.55);
        const f = Math.sin(a * 5 + b.sway) * s * 0.2;
        const g = c.createLinearGradient(-s, -s, s, s);
        g.addColorStop(0, '#ffffff'); g.addColorStop(0.55, '#eaf1fa'); g.addColorStop(1, '#b4c8e0');
        c.fillStyle = g;
        c.beginPath();
        c.moveTo(-s, -s * 0.5 + f); c.quadraticCurveTo(-s * 0.3, -s * 0.95 - f, s * 0.1, -s * 0.55); c.quadraticCurveTo(s * 0.6, -s * 0.3 + f, s, -s * 0.62 - f * 0.5);
        c.quadraticCurveTo(s * 0.76, 0, s * 0.94, s * 0.56 + f); c.quadraticCurveTo(s * 0.4, s * 0.34, 0, s * 0.66 - f); c.quadraticCurveTo(-s * 0.5, s * 0.92, -s * 0.92, s * 0.5); c.quadraticCurveTo(-s * 0.74, 0, -s, -s * 0.5 + f);
        c.fill();
        c.strokeStyle = 'rgba(120,150,185,0.45)'; c.lineWidth = Math.max(1, s * 0.035);
        c.beginPath(); c.moveTo(-s * 0.35, -s * 0.72 - f * 0.4); c.quadraticCurveTo(-s * 0.15, 0, -s * 0.4, s * 0.68); c.moveTo(s * 0.42, -s * 0.42); c.quadraticCurveTo(s * 0.2, 0.1 * s, s * 0.42, s * 0.42); c.stroke();
        c.restore();
      }
      if (level > 1) {
        const box = w * (0.25 + 0.5 * soft((t - 1.4) / 3.2)), wave = (px: number, k: number) => Math.sin(px / (70 * u) + t * (2.2 + k) + k * 2) * 7 * u + Math.sin(px / (31 * u) - t * 1.7) * 3 * u;
        stamp(c, 'tears', box, h - level - 24 * u + wave(box, 1), 96 * u, Math.sin(t * 2.4) * 0.17);
        for (const k of [0, 1]) {
          const g = c.createLinearGradient(0, h - level, 0, h);
          g.addColorStop(0, k ? 'rgba(120,205,255,0.62)' : 'rgba(60,140,230,0.5)'); g.addColorStop(1, 'rgba(14,52,130,0.85)');
          c.fillStyle = g;
          c.beginPath(); c.moveTo(0, h);
          for (let px = 0; px <= w + 12; px += 12) c.lineTo(px, h - level + (k ? 8 * u : 0) + wave(px, k));
          c.lineTo(w, h); c.fill();
        }
        c.strokeStyle = 'rgba(235,250,255,0.8)'; c.lineWidth = 2 * u;
        c.beginPath();
        for (let px = 0; px <= w + 12; px += 12) c.lineTo(px, h - level + 8 * u + wave(px, 1));
        c.stroke();
      }
    },
  };
}

// ---- bravo: hands in the air and roses onto the stage

function bravo(r: Rnd, x: number, big: boolean) {
  const heads = row(r, x, big);
  const roses = Array.from({ length: big ? 26 : 4 }, (_, i) => ({ x: big ? r(0.04, 0.96) : clamp(x + (i - 1.5) * 0.06, 0.05, 0.95), side: r(-0.14, 0.14), peak: r(0.5, 0.96), late: big ? r(0.2, 2.2) : 0.25 + i * 0.2, size: r(74, 104), turn: r(0, TAU), spin: r(-4.5, 4.5) }));
  const petals = Array.from({ length: big ? 60 : 9 }, () => ({ x: big ? r(0, 1) : clamp(x + r(-0.2, 0.2), 0, 1), top: r(0, 0.34), late: r(0.7, big ? 2.8 : 1.7), size: r(18, 36), sway: r(0, TAU), turn: r(0, TAU), fall: r(0.17, 0.3) }));
  const life = big ? 5 : 3.3;
  return {
    life,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      const shown = 1 - soft((t - life + 0.6) / 0.55);
      if (big) {
        // The follow spots find the stage.
        c.save();
        c.globalCompositeOperation = 'lighter';
        for (const k of [-1, 1]) {
          const a = k * (0.42 + Math.sin(t * 1.3 + k) * 0.14), on = soft(t / 0.5) * shown;
          c.save();
          c.translate(w / 2 + k * w * 0.34, -20 * u);
          c.rotate(a);
          const g = c.createLinearGradient(0, 0, 0, h * 1.1);
          g.addColorStop(0, `rgba(255,236,190,${0.42 * on})`); g.addColorStop(1, 'rgba(255,220,150,0)');
          c.fillStyle = g;
          c.beginPath(); c.moveTo(-14 * u, 0); c.lineTo(14 * u, 0); c.lineTo(150 * u, h * 1.1); c.lineTo(-150 * u, h * 1.1); c.fill();
          c.restore();
        }
        c.restore();
      }
      for (const p of petals) {
        const a = t - p.late;
        if (a < 0) continue;
        stamp(c, 'petal', p.x * w + Math.sin(a * 2.2 + p.sway) * 26 * u, p.top * h + a * p.fall * h, p.size * u, p.turn + a * 1.6, clamp(a * 5) * shown, 1, 0.35 + 0.65 * Math.abs(Math.cos(a * 2.6 + p.sway)));
      }
      const G = 1.5 * h;
      for (const b of roses) {
        const a = t - b.late, py = h + 50 * u - Math.sqrt(2 * G * b.peak * h) * a + 0.5 * G * a * a;
        if (a >= 0 && py < h + 60 * u) stamp(c, 'bravo', b.x * w + b.side * w * a, py, b.size * u, b.turn + b.spin * a);
      }
      for (const p of heads) head(c, p.x * w, h, u, p.size, p.hair, Math.sin(t * 3 + p.off) * 0.04, upDown(t - p.late, life - 0.2), t * p.beat * 0.62 + p.off + 0.01);
    },
  };
}

// ---- hush: the usher's torch

function hush(r: Rnd, x: number, big: boolean) {
  const beams = Array.from({ length: big ? 5 : 1 }, (_, i) => ({ from: big ? (i + 0.5) / 5 : x, to: big ? 0.5 + (i - 2) * 0.045 : clamp(1 - x + r(-0.16, 0.16), 0.2, 0.8), off: r(0, TAU), late: big ? i * 0.16 : 0 }));
  const dust = Array.from({ length: 34 }, () => ({ q: r(0.1, 0.95), s: r(-0.8, 0.8), v: r(0.3, 1.2), b: r(1, 2.4) }));
  const life = big ? 3.8 : 2.9;
  return {
    life,
    draw(c: Ctx, t: number, w: number, h: number, u: number) {
      const gone = 1 - soft((t - life + 0.45) / 0.4);
      for (const b of beams) {
        const a = t - b.late;
        if (a <= 0) continue;
        // Switched on, it looks around, finds who was talking and stays there.
        const on = clamp(a * 9) * gone * (big ? 0.34 : 1), seek = soft(a / 0.95), fx = b.from * w, fy = h + 12 * u;
        const tx = (b.to + Math.sin(a * 5 + b.off) * 0.3 * (1 - seek)) * w + Math.sin(a * 2.1) * 6 * u, ty = h * (big ? 0.42 : 0.4) + Math.cos(a * 4 + b.off) * 0.14 * h * (1 - seek);
        const rx = (big ? 190 : 118) * u, ry = rx * 0.74, ang = Math.atan2(ty - fy, tx - fx), nx = Math.cos(ang + Math.PI / 2), ny = Math.sin(ang + Math.PI / 2);
        c.save();
        c.globalCompositeOperation = 'lighter';
        const g = c.createLinearGradient(fx, fy, tx, ty);
        g.addColorStop(0, `rgba(255,246,205,${0.72 * on})`); g.addColorStop(1, `rgba(255,232,160,${0.11 * on})`);
        c.fillStyle = g;
        c.beginPath(); c.moveTo(fx - nx * 9 * u, fy - ny * 9 * u); c.lineTo(fx + nx * 9 * u, fy + ny * 9 * u); c.lineTo(tx + nx * rx * 0.94, ty + ny * ry * 0.94); c.lineTo(tx - nx * rx * 0.94, ty - ny * ry * 0.94); c.fill();
        c.save();
        c.translate(tx, ty);
        c.scale(1, ry / rx);
        const spot = c.createRadialGradient(0, 0, 0, 0, 0, rx);
        spot.addColorStop(0, `rgba(255,248,215,${0.56 * on})`); spot.addColorStop(0.78, `rgba(255,236,170,${0.34 * on})`); spot.addColorStop(0.9, `rgba(255,240,190,${0.42 * on})`); spot.addColorStop(1, 'rgba(255,230,150,0)');
        c.fillStyle = spot;
        c.beginPath(); c.arc(0, 0, rx, 0, TAU); c.fill();
        c.restore();
        c.fillStyle = `rgba(255,250,225,${0.8 * on})`;
        for (const d of dust) {
          const q = (d.q + a * 0.06 * d.v) % 1, wide = q * rx * 0.8;
          c.globalAlpha = 0.25 + 0.6 * Math.abs(Math.sin(a * 3 * d.v + d.s * 9));
          c.beginPath(); c.arc(fx + (tx - fx) * q + nx * wide * d.s, fy + (ty - fy) * q + ny * wide * d.s, d.b * u, 0, TAU); c.fill();
        }
        c.restore();
        if (!big) word(c, 'Shh!', tx, ty, 62 * u * spring((a - 0.75) * 1.8), -0.07, gone, '#fffdf0', '#ffe08a', '#6b4a10');
      }
      if (big) word(c, 'SHHHHH!', w / 2 + Math.sin(t * 40) * 2 * u, h * 0.42, 128 * u * spring((t - 1.05) * 1.6), -0.04, gone, '#fffdf0', '#ffe08a', '#6b4a10');
    },
  };
}

const makers: Record<Throw, (r: Rnd, x: number, big: boolean) => Pick<Act, 'life' | 'draw'>> = { popcorn, tomato, laugh, gasp, tears, bravo, hush };

export class House {
  private acts: Act[] = [];
  private frame = 0;
  private c: Ctx;
  constructor(private canvas: HTMLCanvasElement) {
    this.c = canvas.getContext('2d')!;
  }

  add(kind: Throw, who: string, seed: number, big: boolean) {
    if (!makers[kind]) return;
    const r = chances(seed), x = r(0.14, 0.86);
    // Without movement: the drawing and the name, for a moment.
    const calm = still();
    const what = calm ? { life: 2, draw: (c: Ctx, t: number, w: number, h: number, u: number) => stamp(c, kind, x * w, h - 70 * u, (big ? 130 : 76) * u, 0, clamp(t * 4) * (1 - soft((t - 1.5) / 0.5))) } : makers[kind](r, x, big);
    for (const s of ['puff1', 'puff2', 'puff3', 'petal', kind] as const) sprite(s);
    this.acts.push({ kind, who, x, big, at: performance.now() + 30, ...what });
    // A hand that won't stop doesn't slow the film down.
    if (this.acts.length > 14) this.acts.splice(0, this.acts.length - 14);
    this.frame ||= requestAnimationFrame(this.paint);
  }

  private paint = () => {
    const now = performance.now(), { canvas, c } = this;
    const k = Math.min(1.5, devicePixelRatio || 1), w = canvas.clientWidth, h = canvas.clientHeight;
    if (canvas.width !== Math.round(w * k) || canvas.height !== Math.round(h * k)) {
      canvas.width = Math.round(w * k);
      canvas.height = Math.round(h * k);
    }
    c.setTransform(k, 0, 0, k, 0, 0);
    c.clearRect(0, 0, w, h);
    this.acts = this.acts.filter((a) => now - a.at < a.life * 1000);
    const u = clamp(Math.min(w, h * 1.7) / 900, 0.4, 1.7);
    for (const a of this.acts) {
      const t = (now - a.at) / 1000;
      if (t < 0) continue;
      c.save();
      a.draw(c, t, w, h, u);
      c.restore();
    }
    for (const a of this.acts) this.tag(a, (now - a.at) / 1000, w, h);
    this.frame = this.acts.length ? requestAnimationFrame(this.paint) : 0;
  };

  /** Who it was, at the edge where it came from. */
  private tag(a: Act, t: number, w: number, h: number) {
    const on = clamp(t * 6) * (1 - soft((t - 1.7) / 0.4));
    if (on <= 0 || !a.who) return;
    const { c } = this;
    c.save();
    c.globalAlpha = on;
    c.font = `600 13px ${(letters ||= getComputedStyle(document.body).fontFamily)}`;
    const wide = Math.min(180, c.measureText(a.who).width) + 20, x = clamp(a.x * w - wide / 2, 8, w - wide - 8), y = h - 34;
    c.fillStyle = 'rgba(16,14,18,0.82)';
    c.beginPath(); if (c.roundRect) c.roundRect(x, y, wide, 24, 12); else c.rect(x, y, wide, 24); c.fill();
    c.fillStyle = '#fff';
    c.textBaseline = 'middle';
    c.fillText(a.who, x + 10, y + 12.5, 180);
    c.restore();
  }

  stop() {
    cancelAnimationFrame(this.frame);
    this.frame = 0;
    this.acts = [];
  }
}
