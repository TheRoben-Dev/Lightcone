<script lang="ts" module>
  // What fills the air around a new award: each has its own. Drawn on one canvas that stops by itself.
  import type { AwardKind } from '../lib/awards.svelte';

  type Shape = 'petal' | 'puff' | 'frame' | 'ribbon' | 'glint' | 'mote' | 'streak' | 'leaf' | 'sprinkle' | 'confetti';
  type Move = 'fall' | 'burst' | 'rise' | 'dash' | 'twinkle';
  const airs: Record<AwardKind, { move: Move; n: number; of: Shape[]; tint: string[] }> = {
    ovation: { move: 'fall', n: 34, of: ['petal', 'petal', 'petal', 'mote'], tint: ['#d2283e', '#a31a34', '#f0647a', '#ffd98a'] },
    popcorn: { move: 'burst', n: 30, of: ['puff', 'puff', 'puff', 'mote'], tint: ['#fff1c4', '#ffe39a', '#fff8e4'] },
    reel: { move: 'fall', n: 24, of: ['frame', 'mote', 'glint'], tint: ['#ffd75e', '#fff0b0', '#c9922a'] },
    twist: { move: 'fall', n: 28, of: ['ribbon', 'ribbon', 'mote'], tint: ['#b58cf3', '#8d5bdc', '#efe2ff'] },
    scene: { move: 'rise', n: 34, of: ['mote', 'mote', 'glint'], tint: ['#fff6cf', '#c9d6e6', '#ffffff'] },
    onetake: { move: 'burst', n: 30, of: ['glint', 'confetti', 'mote'], tint: ['#a9ecdf', '#eefffb', '#3fb7a5'] },
    drop: { move: 'rise', n: 40, of: ['mote', 'mote', 'glint'], tint: ['#ffe681', '#fff8d0', '#f2b81f'] },
    ninja: { move: 'dash', n: 20, of: ['streak'], tint: ['#a5e9ff', '#ffffff', '#4cc4f0'] },
    crown: { move: 'burst', n: 42, of: ['confetti', 'confetti', 'ribbon', 'mote'], tint: ['#7b6bff', '#ffd34f', '#ff5f9e', '#e9e3ff'] },
    pull: { move: 'dash', n: 22, of: ['streak', 'glint'], tint: ['#ffd0ee', '#ffdc60', '#ffffff', '#ff9fe0'] },
    tamed: { move: 'fall', n: 30, of: ['leaf', 'leaf', 'leaf', 'mote'], tint: ['#9bd65a', '#6ba336', '#d9f7b0', '#f0c45a'] },
    planet: { move: 'twinkle', n: 46, of: ['glint', 'mote', 'mote'], tint: ['#ffffff', '#ffc29a', '#ff8f6b', '#ffe7c9'] },
    bonfire: { move: 'rise', n: 46, of: ['mote'], tint: ['#ff7a2b', '#ffc16b', '#ffe3a0', '#ff5320'] },
    cake: { move: 'burst', n: 40, of: ['sprinkle', 'sprinkle', 'sprinkle', 'mote'], tint: ['#ff8fae', '#7cc7ff', '#ffe08a', '#b9f0c4', '#ffffff'] },
  };
</script>

<script lang="ts">
  import { onMount } from 'svelte';
  import { still } from '../lib/motion';

  let { kind }: { kind: AwardKind } = $props();
  let canvas: HTMLCanvasElement;

  interface Bit { of: Shape; tint: string; x: number; y: number; vx: number; vy: number; size: number; turn: number; spin: number; flip: number; sway: number; born: number; life: number; near: number }
  const rnd = (a: number, b: number) => a + Math.random() * (b - a);
  const pick = <T,>(l: T[]) => l[Math.floor(Math.random() * l.length)];

  onMount(() => {
    const air = airs[kind];
    if (!air || still()) return;
    const c = canvas.getContext('2d')!;
    const k = Math.min(canvas.clientWidth < 600 ? 1.5 : 2, devicePixelRatio || 1), w = canvas.clientWidth, h = canvas.clientHeight;
    canvas.width = w * k;
    canvas.height = h * k;
    // The middle of the medal, and how much smaller this is than the sizes below were drawn for.
    const at = getComputedStyle(canvas), cx = parseFloat(at.getPropertyValue('--x')), cy = parseFloat(at.getPropertyValue('--y')), m = 0.62;
    // Soft round lights are drawn once and stamped.
    const lights = new Map<string, HTMLCanvasElement>();
    for (const t of air.tint) {
      const l = document.createElement('canvas');
      l.width = l.height = 64;
      const g = l.getContext('2d')!, r = g.createRadialGradient(32, 32, 0, 32, 32, 32);
      r.addColorStop(0, '#fff');
      r.addColorStop(0.16, t);
      r.addColorStop(0.45, t + '44');
      r.addColorStop(1, t + '00');
      g.fillStyle = r;
      g.fillRect(0, 0, 64, 64);
      lights.set(t, l);
    }
    const bits: Bit[] = Array.from({ length: Math.round(air.n * 0.7) }, (_, i) => {
      const near = rnd(0.55, 1.25), b = { of: pick(air.of), tint: pick(air.tint), near, size: rnd(4, 7) * near, turn: rnd(0, 6.28), spin: rnd(-2.2, 2.2), flip: rnd(0, 6.28), sway: rnd(0, 6.28) };
      if (air.move === 'burst') {
        const a = rnd(-Math.PI * 1.06, Math.PI * 0.06), v = rnd(170, 430) * near * m;
        return { ...b, x: cx, y: cy, vx: Math.cos(a) * v * 1.25, vy: Math.sin(a) * v, born: 0.34 + rnd(0, 0.1), life: rnd(1.9, 3.1) };
      }
      if (air.move === 'rise') return { ...b, size: b.size * 0.8, x: rnd(0.08, 0.92) * w, y: cy + rnd(-10, 50), vx: rnd(-10, 10), vy: -rnd(34, 92) * near * m, born: 0.2 + (i / (air.n * 0.7)) * 2.6, life: rnd(1.7, 3) };
      if (air.move === 'dash') return { ...b, x: rnd(-0.15, 0.75) * w, y: rnd(-0.1, 0.55) * h, vx: rnd(620, 980) * near * m, vy: rnd(190, 300) * near * m, born: 0.25 + (i / (air.n * 0.7)) * 1.7, life: rnd(0.45, 0.75) };
      if (air.move === 'twinkle') {
        const a = rnd(0, 6.28), d = rnd(0.24, 1);
        return { ...b, size: b.size * 0.85, x: w / 2 + Math.cos(a) * d * w * 0.46, y: cy + Math.sin(a) * d * 66, vx: Math.cos(a) * 9, vy: Math.sin(a) * 9, born: 0.3 + d * 0.9 + rnd(0, 1.3), life: rnd(1.2, 2.4) };
      }
      return { ...b, x: rnd(0.04, 0.96) * w, y: cy - rnd(66, 110), vx: rnd(-14, 14), vy: rnd(46, 92) * near * m, born: 0.25 + (i / (air.n * 0.7)) * 1.9, life: rnd(2.7, 3.9) };
    });

    function shape(b: Bit, t: number) {
      const s = b.size;
      c.fillStyle = b.tint;
      switch (b.of) {
        case 'petal':
          c.scale(1, 0.45 + 0.55 * Math.abs(Math.cos(b.flip + t * 2.1)));
          c.beginPath(); c.moveTo(0, s); c.bezierCurveTo(-s * 1.15, s * 0.3, -s * 0.8, -s, 0, -s * 0.68); c.bezierCurveTo(s * 0.8, -s, s * 1.15, s * 0.3, 0, s); c.fill();
          break;
        case 'leaf':
          c.scale(0.4 + 0.6 * Math.abs(Math.cos(b.flip + t * 1.8)), 1);
          c.beginPath(); c.moveTo(0, -s * 1.3); c.quadraticCurveTo(s, -s * 0.1, 0, s * 1.3); c.quadraticCurveTo(-s, -s * 0.1, 0, -s * 1.3); c.fill();
          c.strokeStyle = 'rgba(0,0,0,.22)'; c.lineWidth = 0.8; c.beginPath(); c.moveTo(0, -s); c.lineTo(0, s * 1.5); c.stroke();
          break;
        case 'puff':
          for (const [x, y, r, d] of [[-0.45, 0.1, 0.62, 0], [0.45, 0.15, 0.58, 0], [0, -0.45, 0.66, 0], [0.05, 0.3, 0.42, 1]]) { c.fillStyle = d ? '#eaae45' : b.tint; c.beginPath(); c.arc(x * s, y * s, r * s, 0, 6.3); c.fill(); }
          break;
        case 'frame':
          c.scale(1, 0.35 + 0.65 * Math.abs(Math.cos(b.flip + t * 1.7)));
          c.fillRect(-s * 1.15, -s * 0.85, s * 2.3, s * 1.7); c.fillStyle = 'rgba(30,18,4,.82)'; c.fillRect(-s * 0.72, -s * 0.6, s * 1.44, s * 1.2);
          for (const y of [-0.55, 0, 0.55]) { c.fillRect(-s * 1.03, y * s - s * 0.12, s * 0.2, s * 0.24); c.fillRect(s * 0.83, y * s - s * 0.12, s * 0.2, s * 0.24); }
          break;
        case 'ribbon':
          c.strokeStyle = b.tint; c.lineWidth = s * 0.42; c.lineCap = 'round'; c.beginPath();
          for (let i = 0; i <= 12; i++) { const y = (i / 12 - 0.5) * s * 3.6, x = Math.sin(i * 0.75 + t * 4 + b.flip) * s * 0.55; if (i) c.lineTo(x, y); else c.moveTo(x, y); }
          c.stroke();
          break;
        case 'confetti':
          c.scale(1, Math.cos(b.flip + t * 6)); c.fillRect(-s * 0.55, -s * 0.34, s * 1.1, s * 0.68);
          break;
        case 'sprinkle':
          c.beginPath(); c.roundRect(-s * 0.9, -s * 0.24, s * 1.8, s * 0.48, s * 0.24); c.fill();
          break;
      }
    }
    let frame = 0, start = 0, before = 0;
    function draw(ms: number) {
      if (!start) start = before = ms;
      const t = (ms - start) / 1000, dt = Math.min(0.05, (ms - before) / 1000);
      before = ms;
      c.setTransform(k, 0, 0, k, 0, 0);
      c.clearRect(0, 0, w, h);
      let alive = false;
      for (const b of bits) {
        const age = t - b.born;
        if (age < 0) { alive = true; continue; }
        if (age > b.life) continue;
        alive = true;
        if (air.move === 'burst') { const drag = Math.exp(-2.1 * dt); b.vx *= drag; b.vy = b.vy * drag + 210 * m * dt; }
        const sway = air.move === 'fall' ? Math.sin(age * 1.9 + b.sway) * 16 : air.move === 'rise' ? Math.sin(age * 2.4 + b.sway) * 10 : 0;
        b.x += (b.vx + sway) * dt;
        b.y += b.vy * dt;
        b.turn += b.spin * dt;
        const u = age / b.life, seen = Math.min(1, age / (b.life * 0.16)) * Math.min(1, (1 - u) / 0.4);
        c.save();
        c.translate(b.x, b.y);
        if (b.of === 'mote') {
          c.globalCompositeOperation = 'lighter';
          c.globalAlpha = seen * (0.72 + 0.28 * Math.sin(age * 9 + b.sway));
          const d = b.size * 2.5;
          c.drawImage(lights.get(b.tint)!, -d / 2, -d / 2, d, d);
        } else if (b.of === 'glint') {
          c.globalCompositeOperation = 'lighter';
          const g = b.size * 1.5 * (0.35 + 0.65 * Math.abs(Math.sin(age * 2.6 + b.sway)));
          c.globalAlpha = seen;
          c.drawImage(lights.get(b.tint)!, -g * 0.8, -g * 0.8, g * 1.6, g * 1.6);
          c.fillStyle = '#fff';
          c.beginPath(); c.moveTo(0, -g); c.quadraticCurveTo(0, 0, g, 0); c.quadraticCurveTo(0, 0, 0, g); c.quadraticCurveTo(0, 0, -g, 0); c.quadraticCurveTo(0, 0, 0, -g); c.fill();
        } else if (b.of === 'streak') {
          c.globalCompositeOperation = 'lighter';
          c.globalAlpha = seen;
          c.rotate(Math.atan2(b.vy, b.vx));
          const l = b.size * 15, g = c.createLinearGradient(-l, 0, 0, 0);
          g.addColorStop(0, b.tint + '00'); g.addColorStop(1, b.tint);
          c.fillStyle = g;
          c.beginPath(); c.moveTo(-l, 0); c.lineTo(0, -b.size * 0.17); c.lineTo(b.size * 0.5, 0); c.lineTo(0, b.size * 0.17); c.fill();
          c.drawImage(lights.get(b.tint)!, -b.size, -b.size, b.size * 2, b.size * 2);
        } else {
          // The ones further away are fainter.
          c.globalAlpha = seen * Math.min(1, 0.35 + b.near * 0.6);
          c.rotate(b.turn);
          shape(b, t);
        }
        c.restore();
      }
      if (alive) frame = requestAnimationFrame(draw);
      else c.clearRect(0, 0, w, h);
    }
    frame = requestAnimationFrame(draw);
    return () => cancelAnimationFrame(frame);
  });
</script>

<canvas bind:this={canvas} aria-hidden="true"></canvas>

<style>
  canvas { position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none; }
</style>
