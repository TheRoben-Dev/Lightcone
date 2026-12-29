<script lang="ts">
  // "Our feature presentation" (desktop Ui/CinemaArt.cs FeatureCard): black, a frame of marquee
  // bulbs chasing round in the theme's accent, the words, the film's title. About four seconds.
  import { onMount } from 'svelte';
  import { app } from '../lib/store.svelte';

  let { title, ondone }: { title: string; ondone: () => void } = $props();
  let canvas: HTMLCanvasElement;
  let leaving = $state(false);

  onMount(() => {
    const ctx = canvas.getContext('2d')!;
    const accent = getComputedStyle(document.documentElement).getPropertyValue('--accent').trim() || '#e0313f';
    const reduce = document.documentElement.classList.contains('reduce-motion');
    const t0 = performance.now();
    let raf = 0;
    const draw = () => {
      const t = (performance.now() - t0) / 1000;
      const dpr = Math.min(devicePixelRatio || 1, 2);
      const w = canvas.clientWidth, h = canvas.clientHeight;
      if (canvas.width !== Math.round(w * dpr)) {
        canvas.width = Math.round(w * dpr);
        canvas.height = Math.round(h * dpr);
      }
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx.clearRect(0, 0, w, h);
      // The frame: a third of the way in on wide screens, closer to the edge on a phone.
      const ix = w * (w > h ? 0.16 : 0.07), iy = h * (w > h ? 0.26 : 0.3);
      const rw = w - ix * 2, rh = h - iy * 2;
      const step = Math.max(18, Math.min(26, w / 40));
      const per = 2 * (rw + rh);
      const n = Math.floor(per / step);
      const fade = Math.min(1, t * 2);
      const chase = Math.floor(t * 8);
      for (let i = 0; i < n; i++) {
        const d = (i * per) / n;
        let x: number, y: number;
        if (d < rw) [x, y] = [ix + d, iy];
        else if (d < rw + rh) [x, y] = [ix + rw, iy + d - rw];
        else if (d < 2 * rw + rh) [x, y] = [ix + rw - (d - rw - rh), iy + rh];
        else [x, y] = [ix, iy + rh - (d - 2 * rw - rh)];
        const lit = reduce || (i + chase) % 3 === 0;
        ctx.globalAlpha = fade;
        if (lit) {
          const g = ctx.createRadialGradient(x, y, 0, x, y, 12);
          g.addColorStop(0, accent);
          g.addColorStop(1, 'transparent');
          ctx.globalAlpha = 0.28 * fade;
          ctx.fillStyle = g;
          ctx.beginPath();
          ctx.arc(x, y, 12, 0, Math.PI * 2);
          ctx.fill();
          ctx.globalAlpha = fade;
        }
        ctx.fillStyle = accent;
        ctx.filter = lit ? 'brightness(1.5)' : 'brightness(0.45)';
        ctx.beginPath();
        ctx.arc(x, y, lit ? 4.5 : 3.5, 0, Math.PI * 2);
        ctx.fill();
        ctx.filter = 'none';
      }
      if (t > 3.6 && !leaving) leaving = true;
      if (t > 4.1) {
        ondone();
        return;
      }
      raf = requestAnimationFrame(draw);
    };
    raf = requestAnimationFrame(draw);
    return () => cancelAnimationFrame(raf);
  });
</script>

<div class="card" class:leaving>
  <canvas bind:this={canvas}></canvas>
  <div class="words">
    <span class="our label">OUR</span>
    <span class="big label">FEATURE PRESENTATION</span>
    <span class="title" translate="no">{title}</span>
  </div>
  <button class="skip" onclick={ondone} aria-label="Skip"></button>
</div>

<style>
  .card {
    position: absolute;
    inset: 0;
    z-index: 6;
    background: #000;
    transition: opacity 0.5s var(--ease);
  }
  .card.leaving { opacity: 0; }
  canvas { position: absolute; inset: 0; width: 100%; height: 100%; }
  .words {
    position: absolute;
    inset: 0;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 14px;
    text-align: center;
    padding: 0 18%;
  }
  .our { font-size: clamp(12px, 1.6vw, 16px); color: var(--accent-text); letter-spacing: 0.3em; animation: in 0.8s 0.2s var(--ease) both; }
  .big { font-size: clamp(22px, 5vw, 56px); font-weight: 800; color: #fff; letter-spacing: 0.06em; line-height: 1.05; animation: in 0.9s 0.35s var(--ease) both; }
  .title { font-size: clamp(14px, 1.9vw, 20px); color: rgba(255, 255, 255, 0.7); animation: in 0.9s 0.7s var(--ease) both; }
  .skip { position: absolute; inset: 0; }
  @keyframes in { from { opacity: 0; transform: translateY(8px); } }
</style>
