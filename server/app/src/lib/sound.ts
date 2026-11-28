// Menu sounds, synthesised exactly as on desktop (Feedback.cs): a palette per theme, no audio files.

export type Cue = 'move' | 'confirm' | 'back' | 'tab' | 'toggle' | 'error' | 'success' | 'launch';
type Wave = 'sine' | 'square' | 'triangle' | 'saw';
interface Palette { wave: Wave; detune?: number; echo?: number; pitch?: number; decay?: number }
interface Note { from: number; to: number; seconds: number; level?: number; delay?: number }

const RATE = 22050;

function paletteFor(theme: string): Palette {
  switch (theme) {
    case 'terminal': case 'brick': case 'pocket': return { wave: 'square', pitch: 1, decay: 0.8 };
    case 'sixteen': return { wave: 'square', detune: 0.004, pitch: 1.12 };
    case 'nightgrid': return { wave: 'saw', detune: 0.008, pitch: 0.9 };
    case 'polygon': case 'cdera': return { wave: 'triangle', echo: 0.35, pitch: 0.95, decay: 1.3 };
    default: return { wave: 'sine', pitch: 1 };
  }
}

const notes: Record<Cue, Note[]> = {
  move: [{ from: 1320, to: 1320, seconds: 0.022, level: 0.6 }],
  toggle: [{ from: 990, to: 1100, seconds: 0.03, level: 0.7 }],
  tab: [{ from: 880, to: 880, seconds: 0.03, level: 0.7 }, { from: 1175, to: 1175, seconds: 0.035, level: 0.6, delay: 0.035 }],
  confirm: [{ from: 660, to: 660, seconds: 0.04 }, { from: 990, to: 990, seconds: 0.06, level: 0.9, delay: 0.045 }],
  back: [{ from: 740, to: 740, seconds: 0.04 }, { from: 494, to: 494, seconds: 0.06, level: 0.9, delay: 0.045 }],
  success: [{ from: 784, to: 784, seconds: 0.05 }, { from: 988, to: 988, seconds: 0.05, level: 0.9, delay: 0.06 }, { from: 1319, to: 1319, seconds: 0.09, level: 0.8, delay: 0.12 }],
  error: [{ from: 220, to: 196, seconds: 0.09 }, { from: 165, to: 147, seconds: 0.12, level: 0.9, delay: 0.1 }],
  launch: [{ from: 330, to: 990, seconds: 0.22, level: 0.8 }, { from: 1319, to: 1319, seconds: 0.16, level: 0.7, delay: 0.2 }],
};

const gains: Partial<Record<Cue, number>> = { move: 0.45, toggle: 0.6 };

function osc(w: Wave, phase: number) {
  const p = phase - Math.floor(phase);
  switch (w) {
    case 'square': return p < 0.5 ? 1 : -1;
    case 'triangle': return 4 * Math.abs(p - 0.5) - 1;
    case 'saw': return 2 * p - 1;
    default: return Math.sin(p * Math.PI * 2);
  }
}

function render(cue: Cue, pal: Palette): Float32Array {
  const ns = notes[cue];
  const decay = pal.decay ?? 1, pitch = pal.pitch ?? 1, detune = pal.detune ?? 0, echo = pal.echo ?? 0;
  const length = Math.max(...ns.map((n) => (n.delay ?? 0) + n.seconds * decay)) + (echo > 0 ? 0.16 : 0) + 0.01;
  const buf = new Float32Array(Math.floor(length * RATE));
  for (const n of ns) {
    const start = Math.floor((n.delay ?? 0) * RATE);
    const count = Math.floor(n.seconds * decay * RATE);
    let ph = 0, ph2 = 0;
    for (let i = 0; i < count && start + i < buf.length; i++) {
      const t = i / count;
      const f = (n.from + (n.to - n.from) * t) * pitch;
      ph += f / RATE;
      ph2 += (f * (1 + detune)) / RATE;
      let s = osc(pal.wave, ph);
      if (detune > 0) s = (s + osc(pal.wave, ph2)) * 0.5;
      const attack = Math.min(1, i / (RATE * 0.002));
      buf[start + i] += s * attack * Math.exp(-4.5 * t) * (n.level ?? 1);
    }
  }
  if (echo > 0) {
    const d = Math.floor(0.07 * RATE);
    for (let i = buf.length - 1; i >= d; i--) buf[i] += buf[i - d] * echo;
  }
  const level = pal.wave === 'square' ? 0.42 : pal.wave === 'saw' ? 0.55 : 0.6;
  for (let i = 0; i < buf.length; i++) buf[i] = Math.max(-1, Math.min(1, buf[i] * level));
  return buf;
}

/** The projector intro: reel click, latch, sprocket whirr, gate (Ui/ProjectorSound.cs), ~1.55 s. */
function renderProjector(): Float32Array {
  const length = 1.55;
  const buf = new Float32Array(Math.floor(length * RATE));
  // Seeded, so it sounds the same every time (like desktop's Random(24)).
  let seed = 24;
  const noise = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return (seed / 4294967296) * 2 - 1;
  };
  const click = (at: number, level: number, ping: number) => {
    const start = Math.floor(at * RATE), n = Math.floor(0.035 * RATE);
    let prev = 0;
    for (let i = 0; i < n && start + i < buf.length; i++) {
      const t = i / RATE, raw = noise(), hp = raw - prev;
      prev = raw;
      buf[start + i] += (hp * Math.exp(-t * 260) * 0.8 + Math.sin(2 * Math.PI * ping * t) * Math.exp(-t * 90) * 0.35) * level;
    }
  };
  const thunk = (at: number, level: number, pitch: number) => {
    const start = Math.floor(at * RATE), n = Math.floor(0.12 * RATE);
    let lp = 0;
    for (let i = 0; i < n && start + i < buf.length; i++) {
      const t = i / RATE;
      lp += (noise() - lp) * 0.08;
      const f = pitch * (1 + 0.6 * Math.exp(-t * 40));
      buf[start + i] += (Math.sin(2 * Math.PI * f * t) * Math.exp(-t * 32) + lp * 2.2 * Math.exp(-t * 55)) * level;
    }
  };
  click(0.33, 0.55, 2600);
  click(0.37, 0.35, 3100);
  thunk(0.46, 0.55, 140);
  click(0.47, 0.4, 1900);
  const whirrFrom = 0.6;
  let next = whirrFrom, hp2 = 0;
  for (let i = Math.floor(whirrFrom * RATE); i < buf.length; i++) {
    const t = i / RATE;
    const run = Math.min(1, (t - whirrFrom) / 0.45);
    const fade = Math.max(0, Math.min(1, (length - t) / 0.35));
    const hum = Math.sin(2 * Math.PI * (55 + 45 * run) * t) * 0.18 + Math.sin(2 * Math.PI * (110 + 90 * run) * t) * 0.08;
    hp2 += (noise() - hp2) * 0.25;
    buf[i] += (hum + hp2 * 0.06) * run * fade * 0.7;
    if (t >= next) {
      click(t, 0.12 * run * fade + 0.03, 4200);
      next = t + 1 / (10 + 14 * run);
    }
  }
  thunk(1.08, 0.45, 95);
  click(1.09, 0.3, 1500);
  for (let i = 0; i < buf.length; i++) buf[i] = Math.max(-1, Math.min(1, buf[i] * 0.7));
  return buf;
}

/** Four seconds that loop seamlessly (desktop CinemaSound.HumLoop): a 50 Hz motor drone, the 24 fps shutter flutter and a little hiss. */
function renderHum(): Float32Array {
  const n = 4 * RATE;
  const buf = new Float32Array(n);
  let seed = 35;
  const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647) * 2 - 1;
  let lp = 0;
  for (let i = 0; i < n; i++) {
    const t = i / RATE;
    // Whole cycles in 4 s (50, 100, 150, 24 Hz) so the loop point is seamless.
    const motor = Math.sin(2 * Math.PI * 50 * t) * 0.35 + Math.sin(2 * Math.PI * 100 * t) * 0.18 + Math.sin(2 * Math.PI * 150 * t) * 0.06;
    const shutter = 0.75 + 0.25 * Math.sin(2 * Math.PI * 24 * t);
    lp += (rnd() - lp) * 0.08;
    buf[i] = (motor * shutter + lp * 0.5) * 0.5;
  }
  // The hiss isn't periodic: crossfade the last 50 ms into the start.
  const x = Math.floor(RATE * 0.05);
  for (let i = 0; i < x; i++) {
    const k = i / x;
    buf[i] = buf[i] * k + buf[n - x + i] * (1 - k);
  }
  return buf.subarray(0, n - x);
}

class Sound {
  private hum: { src: AudioBufferSourceNode; gain: GainNode } | null = null;
  private humWanted = false;
  private filmPlaying = false;
  private projector: AudioBuffer | null = null;
  private projectorNode: { src: AudioBufferSourceNode; gain: GainNode } | null = null;

  private ctx: AudioContext | null = null;
  private buffers = new Map<Cue, AudioBuffer>();
  private theme = '';
  private volume = 50;
  private lastMove = 0;
  duck = 0;

  configure(theme: string, volume: number, hum = false) {
    this.volume = volume;
    this.humWanted = hum;
    this.updateHum();
    if (theme !== this.theme) {
      this.theme = theme;
      this.buffers.clear();
    }
  }

  /** iOS only allows audio after a touch: called from the first pointerdown. */
  unlock() {
    if (!this.ctx) {
      const AC = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      if (!AC) return;
      this.ctx = new AC();
    }
    if (this.ctx.state === 'suspended') void this.ctx.resume();
    this.updateHum();
  }

  /** The player tells us when a film is running (the hum is silent then, back on pause). */
  setFilmPlaying(on: boolean) {
    this.filmPlaying = on;
    this.updateHum();
  }

  /** Projector hum: in the menus and on pause, 14 dB under the menu sounds; fades in slowly, out quickly. */
  updateHum() {
    const ctx = this.ctx;
    if (!ctx) return;
    const on = this.humWanted && this.volume > 0 && !this.filmPlaying && document.visibilityState === 'visible';
    const now = ctx.currentTime;
    if (on) {
      if (!this.hum) {
        const data = renderHum();
        const b = ctx.createBuffer(1, data.length, RATE);
        b.copyToChannel(data as Float32Array<ArrayBuffer>, 0);
        const src = ctx.createBufferSource();
        src.buffer = b;
        src.loop = true;
        const gain = ctx.createGain();
        gain.gain.value = 0.0001;
        src.connect(gain).connect(ctx.destination);
        src.start();
        this.hum = { src, gain };
      }
      const g = this.hum.gain.gain;
      g.cancelScheduledValues(now);
      g.setValueAtTime(Math.max(g.value, 0.0001), now);
      g.linearRampToValueAtTime(Math.pow(10, this.db(1) / 20 - 14 / 20), now + 2);
    } else if (this.hum) {
      const h = this.hum;
      this.hum = null;
      h.gain.gain.cancelScheduledValues(now);
      h.gain.gain.setValueAtTime(h.gain.gain.value, now);
      h.gain.gain.linearRampToValueAtTime(0.0001, now + 0.4);
      try { h.src.stop(now + 0.45); } catch { /* already stopped */ }
    }
  }

  private db(gain: number) {
    return -36 + (24 * Math.min(100, Math.max(0, this.volume))) / 100 + 20 * Math.log10(gain);
  }

  /** The projector intro's mechanical sounds, at the menu-sound volume. */
  playProjector() {
    if (this.volume <= 0 || !this.ctx) return;
    if (!this.projector) {
      const data = renderProjector();
      this.projector = this.ctx.createBuffer(1, data.length, RATE);
      this.projector.copyToChannel(data as Float32Array<ArrayBuffer>, 0);
    }
    this.stopProjector(0);
    const src = this.ctx.createBufferSource();
    src.buffer = this.projector;
    const gain = this.ctx.createGain();
    gain.gain.value = Math.pow(10, this.db(0.8) / 20);
    src.connect(gain).connect(this.ctx.destination);
    src.start();
    this.projectorNode = { src, gain };
  }

  /** Cuts it short with a quick fade (the picture is there). */
  stopProjector(fade = 0.25) {
    const n = this.projectorNode;
    if (!n || !this.ctx) return;
    this.projectorNode = null;
    const now = this.ctx.currentTime;
    n.gain.gain.setValueAtTime(n.gain.gain.value, now);
    n.gain.gain.linearRampToValueAtTime(0.0001, now + fade);
    try { n.src.stop(now + fade + 0.02); } catch { /* already ended */ }
  }

  play(cue: Cue) {
    if (this.volume <= 0 || !this.ctx) return;
    if (cue === 'move') {
      const now = performance.now();
      if (now - this.lastMove < 45) return;
      this.lastMove = now;
    }
    let b = this.buffers.get(cue);
    if (!b) {
      const data = render(cue, paletteFor(this.theme));
      b = this.ctx.createBuffer(1, data.length, RATE);
      b.copyToChannel(data as Float32Array<ArrayBuffer>, 0);
      this.buffers.set(cue, b);
    }
    const src = this.ctx.createBufferSource();
    src.buffer = b;
    const g = this.ctx.createGain();
    // Same levels as desktop: Full is -12 dB, each quarter of the scale 6 dB, ducked while playing.
    const db = -36 + (24 * Math.min(100, Math.max(0, this.volume))) / 100 + 20 * Math.log10(gains[cue] ?? 0.85) - 12 * this.duck;
    g.gain.value = Math.pow(10, db / 20);
    src.connect(g).connect(this.ctx.destination);
    src.start();
  }
}

export const sound = new Sound();
if (typeof document !== 'undefined') document.addEventListener('visibilitychange', () => sound.updateHum());
