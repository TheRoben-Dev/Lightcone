<script lang="ts">
  // The theme's slow animated backdrop, as on desktop: one fragment shader for most themes, flat-shaded
  // spinning solids for CD era and 32-bit 3D. Drawn small and seldom enough to go unnoticed, paused while hidden or while a film plays, and a
  // still frame when animations are off.
  import { onMount } from 'svelte';
  import { common, bodies } from '../lib/shaders';
  import { photonField } from '../lib/photon';
  import { rgb, type Theme } from '../lib/themes';

  let { theme, animate = true, paused = false }: { theme: Theme; animate?: boolean; paused?: boolean } = $props();

  const STILL = 41;
  // How sharp each backdrop has to be, in canvas pixels per CSS pixel, and how often it is drawn.
  // Soft light and smoke look the same drawn small and scaled up; blocks are drawn one pixel per
  // half block and scaled without smoothing. Themes with fine dots or lines keep full sharpness.
  const LOOK: Record<string, { scale: number; fps: number }> = {
    lightcone: { scale: 0.75, fps: 24 },
    dark: { scale: 0.25, fps: 15 },
    brick: { scale: 0.5, fps: 15 },
    pocket: { scale: 0.5, fps: 15 },
    nightgrid: { scale: 1, fps: 30 },
    terminal: { scale: 1, fps: 20 },
    sixteen: { scale: 0.75, fps: 30 },
    cdera: { scale: 1, fps: 24 },
    polygon: { scale: 0.4, fps: 24 },
    dossier: { scale: 1, fps: 10 },
  };
  // svelte-ignore state_referenced_locally
  const look = LOOK[theme.id] ?? { scale: 1, fps: 30 };
  // svelte-ignore state_referenced_locally
  const blocky = ['brick', 'pocket', 'polygon'].includes(theme.id);
  let canvas: HTMLCanvasElement;
  let canvas2d: HTMLCanvasElement;

  const solid = theme.id === 'cdera' || theme.id === 'polygon' || theme.id === 'dossier';

  onMount(() => {
    let raf = 0;
    let last = 0;
    let t = STILL;
    let stop = () => {};
    const start = performance.now();

    if (theme.id === 'dossier') {
      // The still field is drawn once per window size; only the red ray moves, ten times a second.
      let ray: ((t: number) => void) | null = null;
      let size = '', drawn = -1;
      stop = loop(() => {
        const w = canvas2d.clientWidth, h = canvas2d.clientHeight;
        if (w < 64 || h < 64) return;
        if (size !== `${w}x${h}`) {
          size = `${w}x${h}`;
          ray = photonField(canvas2d, w, h);
          drawn = -1;
        }
        if (Math.floor(t * 10) === drawn) return;
        drawn = Math.floor(t * 10);
        ray?.(t);
      });
    } else if (!solid) {
      const gl = canvas.getContext('webgl2', { premultipliedAlpha: true, antialias: false, alpha: true, powerPreference: 'low-power' });
      if (!gl) return;
      const vs = `#version 300 es\nin vec2 p;\nvoid main(){ gl_Position = vec4(p, 0.0, 1.0); }`;
      const body = (bodies[theme.id] ?? bodies.dark).replace('void main()', 'void body()');
      const fs = common + body + '\nvoid main(){ fragOut = vec4(0.0); body(); outColor = vec4(fragOut.rgb * fragOut.a, fragOut.a); }';
      const prog = gl.createProgram()!;
      for (const [type, src] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]] as const) {
        const s = gl.createShader(type)!;
        gl.shaderSource(s, src);
        gl.compileShader(s);
        if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) console.warn(gl.getShaderInfoLog(s));
        gl.attachShader(prog, s);
      }
      gl.linkProgram(prog);
      gl.useProgram(prog);
      const buf = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, buf);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
      const loc = gl.getAttribLocation(prog, 'p');
      gl.enableVertexAttribArray(loc);
      gl.vertexAttribPointer(loc, 2, gl.FLOAT, false, 0, 0);
      const u = (n: string) => gl.getUniformLocation(prog, n);
      const col = (n: string, hex: string) => {
        const [r, g, b] = rgb(hex);
        gl.uniform4f(u(n), r / 255, g / 255, b / 255, 1);
      };
      col('bg', theme.bg);
      col('accent', theme.accent);
      col('info', theme.info);
      col('line', theme.line);
      col('text', theme.text);
      const uT = u('t'), uSize = u('size'), uRes = u('res');
      const draw = () => {
        const w = canvas.clientWidth, h = canvas.clientHeight;
        const scale = look.scale;
        const pw = Math.max(1, Math.round(w * scale)), ph = Math.max(1, Math.round(h * scale));
        if (canvas.width !== pw || canvas.height !== ph) {
          canvas.width = pw;
          canvas.height = ph;
        }
        gl.viewport(0, 0, pw, ph);
        gl.uniform1f(uT, t);
        gl.uniform2f(uSize, w, h);
        gl.uniform2f(uRes, pw, ph);
        gl.clearColor(0, 0, 0, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
      };
      stop = loop(draw);
    } else {
      const ctx = canvas2d.getContext('2d')!;
      const shapes = theme.id === 'cdera'
        ? [
            { solid: icosa, c: [0.8, 0.64], r: 0.24, spin: [0.11, 0.17, 0.05], color: theme.accent },
            { solid: octa, c: [0.14, 0.8], r: 0.12, spin: [0.19, -0.13, 0.08], color: theme.info },
            { solid: tetra, c: [0.56, 0.16], r: 0.075, spin: [-0.15, 0.21, 0.12], color: theme.accent },
          ]
        : [
            { solid: icosa, c: [0.78, 0.6], r: 0.2, spin: [0.13, 0.19, 0.04], color: theme.accent },
            { solid: octa, c: [0.18, 0.74], r: 0.13, spin: [0.21, -0.11, 0.09], color: theme.info },
            { solid: tetra, c: [0.6, 0.18], r: 0.09, spin: [-0.17, 0.23, 0.1], color: theme.good },
            { solid: octa, c: [0.33, 0.28], r: 0.06, spin: [0.25, 0.14, -0.08], color: theme.warn },
          ];
      const draw = () => {
        const w = canvas2d.clientWidth, h = canvas2d.clientHeight;
        // 32-bit 3D renders at a low resolution and scales up without smoothing, like the era.
        const lowRes = look.scale;
        const pw = Math.round(w * lowRes), ph = Math.round(h * lowRes);
        if (canvas2d.width !== pw || canvas2d.height !== ph) {
          canvas2d.width = pw;
          canvas2d.height = ph;
        }
        ctx.setTransform(lowRes, 0, 0, lowRes, 0, 0);
        ctx.clearRect(0, 0, w, h);
        if (theme.id === 'polygon') drawFloor(ctx, w, h, t, theme);
        const light = norm([-0.5, -0.7, -1]);
        shapes.forEach((s, i) => {
          const r = s.r * h;
          const cx = s.c[0] * w, cy = s.c[1] * h + Math.sin(t * 0.2 + i * 2.1) * h * 0.012;
          const wob = theme.id === 'polygon' ? 0.004 : 0;
          const pts = s.solid.v.map((v) => {
            let p = rotX(v, t * s.spin[0]);
            p = rotY(p, t * s.spin[1]);
            p = rotZ(p, t * s.spin[2]);
            return p;
          });
          const d = 4;
          const proj = (v: number[]) => {
            // PS1-style vertex snapping: positions jump to a coarse grid.
            const x = cx + v[0] * (r * d) / (d + v[2]);
            const y = cy + v[1] * (r * d) / (d + v[2]);
            return wob ? [Math.round(x / 3) * 3, Math.round(y / 3) * 3] : [x, y];
          };
          const faces = [...s.solid.f].sort((a, b) => pts[b[0]][2] + pts[b[1]][2] + pts[b[2]][2] - (pts[a[0]][2] + pts[a[1]][2] + pts[a[2]][2]));
          for (const f of faces) {
            const [a, b, c] = [pts[f[0]], pts[f[1]], pts[f[2]]];
            let n = norm(cross(sub(b, a), sub(c, a)));
            const mid = [(a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3];
            if (dot(n, mid) < 0) n = n.map((x) => -x);
            if (n[2] > 0) continue;
            const shade = 0.35 + 0.65 * Math.max(0, dot(n, light));
            const [cr, cg, cb] = rgb(s.color);
            const poly = [proj(a), proj(b), proj(c)];
            ctx.beginPath();
            ctx.moveTo(poly[0][0], poly[0][1]);
            ctx.lineTo(poly[1][0], poly[1][1]);
            ctx.lineTo(poly[2][0], poly[2][1]);
            ctx.closePath();
            const alpha = theme.id === 'polygon' ? 0.22 : 0.11;
            ctx.fillStyle = `rgba(${cr * shade | 0},${cg * shade | 0},${cb * shade | 0},${alpha})`;
            ctx.fill();
            ctx.strokeStyle = `rgba(${Math.min(255, cr + 50)},${Math.min(255, cg + 50)},${Math.min(255, cb + 50)},0.2)`;
            ctx.lineWidth = 1.5;
            ctx.stroke();
          }
        });
      };
      stop = loop(draw);
    }

    function loop(draw: () => void) {
      const tick = (now: number) => {
        raf = requestAnimationFrame(tick);
        if (document.hidden || paused) return;
        if (!animate) {
          if (t !== STILL || last === 0) {
            t = STILL;
            last = now;
            draw();
          }
          return;
        }
        // Half a screen frame of slack, so 30 a second doesn't fall to 20 on a 60 Hz screen.
        if (now - last < 1000 / look.fps - 8) return;
        last = now;
        t = STILL + (now - start) / 1000;
        draw();
      };
      raf = requestAnimationFrame(tick);
      const onResize = () => draw();
      window.addEventListener('resize', onResize);
      return () => window.removeEventListener('resize', onResize);
    }

    return () => {
      cancelAnimationFrame(raf);
      stop();
    };
  });

  // ---- tiny 3D helpers (the desktop's Solid class) ----
  type V = number[];
  function sub(a: V, b: V) { return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]; }
  function cross(a: V, b: V) { return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]; }
  function dot(a: V, b: V) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
  function norm(a: V) { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; }
  function rotX(v: V, a: number) { const c = Math.cos(a), s = Math.sin(a); return [v[0], v[1] * c - v[2] * s, v[1] * s + v[2] * c]; }
  function rotY(v: V, a: number) { const c = Math.cos(a), s = Math.sin(a); return [v[0] * c + v[2] * s, v[1], -v[0] * s + v[2] * c]; }
  function rotZ(v: V, a: number) { const c = Math.cos(a), s = Math.sin(a); return [v[0] * c - v[1] * s, v[0] * s + v[1] * c, v[2]]; }
  function makeSolid(verts: V[]) {
    const v = verts.map(norm);
    let edge = Infinity;
    for (let i = 0; i < v.length; i++) for (let j = i + 1; j < v.length; j++) edge = Math.min(edge, Math.hypot(...sub(v[i], v[j])));
    const isEdge = (a: number, b: number) => Math.abs(Math.hypot(...sub(v[a], v[b])) - edge) < 1e-3;
    const f: number[][] = [];
    for (let a = 0; a < v.length; a++) for (let b = a + 1; b < v.length; b++) for (let c = b + 1; c < v.length; c++)
      if (isEdge(a, b) && isEdge(b, c) && isEdge(a, c)) f.push([a, b, c]);
    return { v, f };
  }
  const PHI = 1.618034;
  const tetra = makeSolid([[1, 1, 1], [1, -1, -1], [-1, 1, -1], [-1, -1, 1]]);
  const octa = makeSolid([[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]]);
  const icosa = makeSolid([-1, 1].flatMap((a) => [-PHI, PHI].flatMap((b) => [[0, a, b], [a, b, 0], [b, 0, a]])));

  /** 32-bit 3D: a fogged, scrolling wireframe floor under the shapes. */
  function drawFloor(ctx: CanvasRenderingContext2D, w: number, h: number, t: number, th: Theme) {
    const horizon = h * 0.58;
    const [r, g, b] = rgb(th.info);
    for (let i = 0; i < 14; i++) {
      const z = ((i + (t * 0.35) % 1) / 14);
      const y = horizon + (h - horizon) * z * z;
      ctx.strokeStyle = `rgba(${r},${g},${b},${0.03 + z * 0.1})`;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(0, Math.round(y));
      ctx.lineTo(w, Math.round(y));
      ctx.stroke();
    }
    for (let i = -12; i <= 12; i++) {
      ctx.strokeStyle = `rgba(${r},${g},${b},0.06)`;
      ctx.beginPath();
      ctx.moveTo(w / 2 + i * 14, horizon);
      ctx.lineTo(w / 2 + i * w * 0.18, h);
      ctx.stroke();
    }
  }
</script>

{#if solid}
  <canvas class="bg" class:pixelated={blocky} bind:this={canvas2d} aria-hidden="true"></canvas>
{:else}
  <canvas class="bg" class:pixelated={blocky} bind:this={canvas} aria-hidden="true"></canvas>
{/if}
<div class="decor" aria-hidden="true"></div>

<style>
  .bg {
    position: fixed;
    inset: 0;
    width: 100vw;
    height: 100vh;
    height: 100lvh;
    pointer-events: none;
    z-index: 0;
  }
  .pixelated {
    image-rendering: pixelated;
  }
  .decor {
    position: fixed;
    inset: 0;
    pointer-events: none;
    z-index: 0;
  }
  :global(html[data-decor='dots']) .decor {
    background-image: radial-gradient(circle at 1px 1px, color-mix(in srgb, var(--line) 90%, transparent) 1px, transparent 1.5px);
    background-size: 16px 16px;
    opacity: 0.8;
  }
  :global(html[data-decor='scanlines']) .decor {
    background: repeating-linear-gradient(to bottom, rgba(0, 0, 0, 0.22) 0, rgba(0, 0, 0, 0.22) 1px, transparent 1px, transparent 3px);
  }
  :global(html[data-decor='pixels']) .decor {
    background-image: linear-gradient(to right, rgba(0, 0, 0, 0.05) 1px, transparent 1px), linear-gradient(to bottom, rgba(0, 0, 0, 0.05) 1px, transparent 1px);
    background-size: 4px 4px;
  }
</style>
