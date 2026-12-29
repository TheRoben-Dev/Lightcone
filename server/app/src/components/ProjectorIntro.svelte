<script lang="ts">
  // The projector intro, ported from desktop (Playback/ProjectorIntro.cs + ProjectorShader.cs):
  // darkness, the lamp strikes, a cone of light opens through haze and dust towards a screen just
  // out of frame. It never holds playback back: once the first frame is there the film goes up on
  // the screen and the camera turns and pushes in until the screen is the player's own picture.
  import { onMount } from 'svelte';
  import { sound } from '../lib/sound';
  import tipsText from '../lib/tips.txt?raw';

  let { video, title, ready, ondone }: { video: HTMLVideoElement; title: string; ready: boolean; ondone: () => void } = $props();

  let canvas: HTMLCanvasElement;
  let fade = $state(1);
  let labels = $state(0);
  let tipLabels = $state(0);

  const tips = tipsText.split('\n').map((l) => l.trim()).filter((l) => l && !l.startsWith('#'));
  const tip = pickTip();

  function pickTip() {
    if (!tips.length) return '';
    let last = '';
    try { last = sessionStorage.getItem('lc-tip') ?? ''; } catch {}
    let t = tips[Math.floor(Math.random() * tips.length)];
    if (t === last && tips.length > 1) t = tips[(tips.indexOf(t) + 1) % tips.length];
    try { sessionStorage.setItem('lc-tip', t); } catch {}
    return t;
  }

  type V2 = [number, number];
  type M3 = [number[], number[], number[]];
  const STRIKE = 0.42, PUSH_DELAY = 0.25, PUSH_TIME = 2.6;
  const SCREEN: V2[] = [[1.05, 0.31], [1.25, 0.18], [1.25, 0.82], [1.05, 0.67]];
  const VIA: V2[] = [[0.44, 0.31], [0.8, 0.21], [0.8, 0.79], [0.44, 0.69]];
  const FRAME: V2[] = [[0, 0], [1, 0], [1, 1], [0, 1]];

  /** The 3x3 perspective map taking each `from` corner onto `to` (Gaussian elimination, h33 = 1). */
  function solve(from: V2[], to: V2[]): M3 {
    const a: number[][] = [];
    for (let i = 0; i < 4; i++) {
      const [x, y] = from[i], [u, v] = to[i];
      a.push([x, y, 1, 0, 0, 0, -x * u, -y * u, u]);
      a.push([0, 0, 0, x, y, 1, -x * v, -y * v, v]);
    }
    for (let col = 0; col < 8; col++) {
      let piv = col;
      for (let r = col + 1; r < 8; r++) if (Math.abs(a[r][col]) > Math.abs(a[piv][col])) piv = r;
      if (Math.abs(a[piv][col]) < 1e-12) return [[1, 0, 0], [0, 1, 0], [0, 0, 1]];
      [a[col], a[piv]] = [a[piv], a[col]];
      for (let r = 0; r < 8; r++) {
        if (r === col) continue;
        const f = a[r][col] / a[col][col];
        for (let c = col; c < 9; c++) a[r][c] -= f * a[col][c];
      }
    }
    const h = a.map((row, i) => row[8] / row[i]);
    return [[h[0], h[1], h[2]], [h[3], h[4], h[5]], [h[6], h[7], 1]];
  }

  const ease = (x: number) => {
    x = Math.pow(Math.min(1, Math.max(0, x)), 0.8);
    return x * x * x * (x * (x * 6 - 15) + 10);
  };

  const VERT = `#version 300 es
in vec2 pos; void main() { gl_Position = vec4(pos, 0.0, 1.0); }`;

  const FRAG = `#version 300 es
precision highp float;
out vec4 fragOut;
uniform vec2 size;
uniform float t, lamp, spread, push, show, screen_x, vid_aspect;
uniform vec3 warm, h0, h1, h2, g0, g1, g2;
uniform sampler2D video;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
  vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
  return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
float fbm(vec2 p) {
  float v = 0.0; float a = 0.5;
  for (int i = 0; i < 5; i++) { v += a * noise(p); p = p * 2.03 + vec2(17.1, 9.2); a *= 0.5; }
  return v;
}
void main() {
  vec2 UV = vec2(gl_FragCoord.x / size.x, 1.0 - gl_FragCoord.y / size.y);
  float aspect = size.x / size.y;
  vec3 o = vec3(UV, 1.0);
  vec3 hs = vec3(dot(h0, o), dot(h1, o), dot(h2, o));
  vec2 suv = hs.xy / hs.z;
  vec3 sv = vec3(suv, 1.0);
  vec3 gs = vec3(dot(g0, sv), dot(g1, sv), dot(g2, sv));
  vec2 loc = gs.xy / gs.z;
  vec2 lpx = fwidth(loc) * 0.75;
  float inside = smoothstep(-lpx.x, lpx.x, loc.x) * smoothstep(-lpx.x, lpx.x, 1.0 - loc.x)
               * smoothstep(-lpx.y, lpx.y, loc.y) * smoothstep(-lpx.y, lpx.y, 1.0 - loc.y);
  float past = smoothstep(screen_x - 0.035, screen_x + 0.002, suv.x);
  vec2 p = vec2(suv.x * aspect, 1.0 - suv.y);
  float frame = floor(t * 24.0);
  vec2 src = vec2(-0.06, 0.84) + (vec2(hash(vec2(frame, 1.0)), hash(vec2(frame, 2.0))) - 0.5) * 0.0012;
  vec2 dir = normalize(vec2(1.0, -0.2));
  vec2 v = p - src;
  float along = dot(v, dir);
  float across = dot(v, vec2(-dir.y, dir.x));
  float ang = atan(across, max(along, 1e-3));
  float half_w = mix(0.035, 0.15, spread);
  float edge = 1.0 - smoothstep(half_w * 0.55, half_w, abs(ang));
  float core = 1.0 - smoothstep(0.0, half_w * 0.6, abs(ang));
  float cone = edge * (0.55 + 0.45 * core) * step(0.0, along);
  float fall = 1.0 / (1.0 + along * 0.9) + exp(-along * 2.5) * 0.8;
  vec2 hp = p * vec2(2.2, 3.2);
  float smoke = fbm(hp + vec2(t * 0.05, t * 0.018));
  smoke = mix(smoke, fbm(hp * 1.9 - vec2(t * 0.03, -t * 0.025) + 4.0), 0.45);
  float density = 0.18 + 1.5 * smoothstep(0.3, 0.8, smoke);
  float rays = noise(vec2(ang * 140.0, frame * 0.37)) * 0.6 + noise(vec2(ang * 48.0, frame * 0.21 + 3.0)) * 0.4;
  float picture = mix(0.82, 1.12, rays);
  float frame_flick = 0.97 + 0.03 * hash(vec2(frame, 7.0));
  float beam = cone * fall * density * picture * frame_flick * lamp * (1.0 - past);
  float dust = 0.0;
  for (int l = 0; l < 3; l++) {
    float fl = float(l);
    float scale = 26.0 - fl * 7.0;
    vec2 q = p * scale + vec2(t * (0.25 + fl * 0.12), sin(t * 0.3 + fl) * 0.4 - t * (0.05 + fl * 0.03));
    vec2 cell = floor(q);
    vec2 f = fract(q);
    float h = hash(cell + fl * 13.0);
    if (h > 0.72) {
      vec2 c = vec2(hash(cell + 1.7), hash(cell + 4.3)) * 0.7 + 0.15;
      c += 0.12 * vec2(sin(t * (0.6 + h) + h * 30.0), cos(t * (0.5 + h) + h * 20.0));
      float r = 0.035 + fl * 0.03;
      float d = length(f - c);
      float twinkle = 0.55 + 0.45 * sin(t * (2.0 + h * 3.0) + h * 40.0);
      dust += (1.0 - smoothstep(r * 0.2, r, d)) * twinkle * (0.5 + fl * 0.35);
    }
  }
  dust *= cone * fall * lamp * 1.6 * (1.0 - past);
  vec2 w = p - src;
  float glow = exp(-length(w) * 14.0) * 2.6 + exp(-length(w) * 4.0) * 0.35;
  glow += exp(-abs(w.y) * 160.0) * exp(-abs(w.x) * 7.0) * 0.14;
  glow *= lamp;
  float scatter = exp(-abs(across) * 3.5) * step(-0.2, along) * 0.05 * lamp;
  vec3 tint = warm * vec3(1.05, 0.93, 0.78);
  vec3 col = vec3(0.012, 0.010, 0.012);
  col += tint * (beam * 1.05 + scatter);
  col += mix(tint, vec3(1.0), 0.4) * dust * 0.55;
  col += mix(tint, vec3(1.0), 0.6) * glow;
  vec2 lc = loc - 0.5;
  float out_d = max(max(abs(lc.x), abs(lc.y)) - 0.5, 0.0);
  col += tint * exp(-out_d * 18.0) * (1.0 - inside) * 0.05 * lamp * (1.0 - past * 0.5) * step(0.0, gs.z);
  float hot = exp(-dot(lc * vec2(1.6, 2.2), lc * vec2(1.6, 2.2)) * 2.2);
  vec3 blank = mix(tint, vec3(1.0), 0.25) * lamp * frame_flick * (0.18 + 0.55 * hot) * (0.9 + 0.2 * smoke);
  col += blank * inside * (1.0 - show);
  col = 1.0 - exp(-col * 1.35);
  float k = vid_aspect / aspect;
  vec2 vuv = k > 1.0 ? vec2(loc.x, (loc.y - 0.5) * k + 0.5) : vec2((loc.x - 0.5) / k + 0.5, loc.y);
  float in_pic = step(0.0, vuv.x) * step(vuv.x, 1.0) * step(0.0, vuv.y) * step(vuv.y, 1.0);
  vec3 film = texture(video, clamp(vuv, 0.0, 1.0)).rgb * in_pic;
  col = mix(col, film, inside * show);
  vec2 vc = UV - 0.5;
  col *= 1.0 - dot(vc, vc) * 0.9 * (1.0 - push);
  float grain = hash(floor(UV * size / 1.5) + frame * 1.37) - 0.5;
  col += grain * 0.035 * (1.0 - push);
  col += (hash(UV * size + 0.5) - 0.5) / 255.0 * (1.0 - push);
  fragOut = vec4(max(col, 0.0), 1.0);
}`;

  onMount(() => {
    const gl = canvas.getContext('webgl2', { antialias: false, alpha: false, premultipliedAlpha: false });
    if (!gl) {
      ondone();
      return;
    }
    const shader = (type: number, src: string) => {
      const s = gl.createShader(type)!;
      gl.shaderSource(s, src);
      gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) console.error(gl.getShaderInfoLog(s));
      return s;
    };
    const prog = gl.createProgram()!;
    gl.attachShader(prog, shader(gl.VERTEX_SHADER, VERT));
    gl.attachShader(prog, shader(gl.FRAGMENT_SHADER, FRAG));
    gl.linkProgram(prog);
    if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) {
      console.error(gl.getProgramInfoLog(prog));
      ondone();
      return;
    }
    gl.useProgram(prog);
    const buf = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    const loc = gl.getAttribLocation(prog, 'pos');
    gl.enableVertexAttribArray(loc);
    gl.vertexAttribPointer(loc, 2, gl.FLOAT, false, 0, 0);
    const u = (n: string) => gl.getUniformLocation(prog, n);
    const tex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([0, 0, 0, 255]));
    gl.uniform1i(u('video'), 0);
    gl.uniform3f(u('warm'), 1, 0.85, 0.64);
    const g = solve(SCREEN, FRAME);
    gl.uniform3fv(u('g0'), g[0]);
    gl.uniform3fv(u('g1'), g[1]);
    gl.uniform3fv(u('g2'), g[2]);
    gl.uniform1f(u('screen_x'), SCREEN[0][0]);

    // Draw at most ~1.5x device pixels: the scene is soft, and the iPad Pro panel is huge.
    const resize = () => {
      const dpr = Math.min(window.devicePixelRatio || 1, 1.5);
      canvas.width = Math.round(canvas.clientWidth * dpr);
      canvas.height = Math.round(canvas.clientHeight * dpr);
      gl.viewport(0, 0, canvas.width, canvas.height);
      gl.uniform2f(u('size'), canvas.width, canvas.height);
    };
    resize();
    window.addEventListener('resize', resize);

    sound.playProjector();
    const t0 = performance.now();
    let readyAt = -1;
    let raf = 0;
    let videoOk = true;

    const frame = () => {
      const t = (performance.now() - t0) / 1000;
      if (readyAt < 0 && ready) readyAt = t;
      const since = readyAt < 0 ? -1 : t - readyAt;
      let lamp = 0;
      if (t > STRIKE) {
        const k = t - STRIKE;
        lamp = k < 0.05 ? 0.55 : k < 0.11 ? 0.08 : k < 0.18 ? 0.8 : k < 0.23 ? 0.3 : Math.min(1, 0.55 + (k - 0.23) * 1.4);
      }
      let open = Math.min(1, Math.max(0, (t - STRIKE - 0.15) / 1.1));
      if (since >= 0) {
        lamp = Math.max(lamp, Math.min(1, since * 4));
        open = Math.max(open, Math.min(1, since * 2.5));
      }
      lamp *= 0.985 + 0.015 * Math.sin(t * 9.1) * Math.sin(t * 5.3);
      const spread = 1 - Math.pow(1 - open, 3);
      const show = since < 0 ? 0 : Math.min(1, since / 0.6);
      const move = since < 0 ? 0 : Math.min(1, Math.max(0, (since - PUSH_DELAY) / PUSH_TIME));
      const push = ease(move);

      // Camera: the screen's corners curve (through VIA) from rest to the frame's corners.
      const a = 1 - push;
      const drift: V2 = [(Math.sin(t * 0.61) + 0.4 * Math.sin(t * 1.37 + 2)) * 0.006 * a, 0.6 * Math.sin(t * 0.47 + 1) * 0.006 * a];
      const settle = move <= 0.62 ? 0 : 0.022 * Math.sin((Math.PI * (move - 0.62)) / 0.38) ** 2;
      const now = SCREEN.map((s, i): V2 => {
        const cx = s[0] * a * a + VIA[i][0] * 2 * a * push + FRAME[i][0] * push * push;
        const cy = s[1] * a * a + VIA[i][1] * 2 * a * push + FRAME[i][1] * push * push;
        return [(cx - 0.5) * (1 + settle) + 0.5 + drift[0], (cy - 0.5) * (1 + settle) + 0.5 + drift[1]];
      });
      const h = solve(now, SCREEN);
      gl.uniform3fv(u('h0'), h[0]);
      gl.uniform3fv(u('h1'), h[1]);
      gl.uniform3fv(u('h2'), h[2]);
      gl.uniform1f(u('t'), t);
      gl.uniform1f(u('lamp'), lamp);
      gl.uniform1f(u('spread'), spread);
      gl.uniform1f(u('show'), show);
      gl.uniform1f(u('push'), push);
      if (since >= 0 && videoOk && video.readyState >= 2 && video.videoWidth > 0) {
        try {
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, video);
          gl.uniform1f(u('vid_aspect'), video.videoWidth / video.videoHeight);
        } catch {
          videoOk = false; // a frame we can't read (shouldn't happen same-origin): the light stays blank
        }
      }
      gl.drawArrays(gl.TRIANGLES, 0, 3);

      const lab = since < 0 ? 1 : Math.max(0, 1 - since / 0.3);
      labels = Math.min(1, Math.max(0, (t - 0.75) / 0.6)) * 0.9 * lab;
      tipLabels = Math.min(1, Math.max(0, (t - 1.0) / 0.6)) * 0.8 * lab;
      if (since >= PUSH_DELAY + PUSH_TIME) {
        fade = 0;
        sound.stopProjector();
        ondone();
        return;
      }
      raf = requestAnimationFrame(frame);
    };
    raf = requestAnimationFrame(frame);

    return () => {
      cancelAnimationFrame(raf);
      window.removeEventListener('resize', resize);
      sound.stopProjector();
      gl.getExtension('WEBGL_lose_context')?.loseContext();
    };
  });
</script>

<div class="intro" style="opacity: {fade}">
  <canvas bind:this={canvas}></canvas>
  <div class="text">
    <p class="title label" style="opacity: {labels}" translate="no">{title}</p>
    {#if tip}<p class="tip" style="opacity: {tipLabels}">{tip}</p>{/if}
  </div>
</div>

<style>
  .intro {
    position: absolute;
    inset: 0;
    z-index: 5;
    background: #030303;
    pointer-events: none;
  }
  canvas {
    width: 100%;
    height: 100%;
    display: block;
  }
  .text {
    position: absolute;
    left: max(32px, var(--safe-left));
    right: max(32px, var(--safe-right));
    bottom: calc(12vh + var(--safe-bottom));
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 10px;
    text-align: center;
  }
  .title {
    margin: 0;
    font-size: clamp(18px, 2.4vw, 26px);
    font-weight: 600;
    color: #f4ede4;
  }
  .tip {
    margin: 0;
    max-width: 640px;
    font-size: clamp(13px, 1.6vw, 16px);
    line-height: 1.4;
    color: rgba(244, 237, 228, 0.75);
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
</style>
