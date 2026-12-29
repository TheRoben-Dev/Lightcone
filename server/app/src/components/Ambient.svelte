<script lang="ts">
  // Ambient mode (desktop AmbientMode): after a few idle minutes on the menus, a slow slideshow of
  // the library's artwork with a clock, moving a little each time so nothing burns in on an OLED.
  // Any touch or key brings the menus back without doing anything else.
  import { locale } from '../lib/i18n.svelte';
  import { onMount } from 'svelte';
  import { api, type Item } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { music } from '../lib/music.svelte';
  import { tileColor } from '../lib/themes';

  const SLIDE = 14_000;
  let showing = $state(false);
  let pool: Item[] = [];
  let slides = $state<{ item: Item; key: number; x: number; y: number }[]>([]);
  let now = $state(new Date());
  let idleTimer = 0;
  let slideTimer = 0;
  let clockTimer = 0;
  let n = 0;
  let endedAt = 0;

  const minutes = $derived(app.settings?.ambientMinutes ?? 5);

  function arm() {
    clearTimeout(idleTimer);
    if (minutes > 0 && !app.playing) idleTimer = window.setTimeout(begin, minutes * 60_000);
  }

  async function begin() {
    if (app.playing || document.visibilityState !== 'visible') return arm();
    if (!pool.length) {
      try {
        const [m, s] = await Promise.all([api.library('movie'), api.library('show')]);
        pool = [...m.items, ...s.items].sort(() => Math.random() - 0.5);
      } catch {
        pool = [];
      }
    }
    if (!pool.length) return arm();
    showing = true;
    next();
    slideTimer = window.setInterval(next, SLIDE);
    clockTimer = window.setInterval(() => (now = new Date()), 10_000);
    now = new Date();
  }

  function next() {
    const item = pool[n++ % pool.length];
    // A different spot each time, within a gentle range.
    const x = (Math.random() - 0.5) * 16;
    const y = (Math.random() - 0.5) * 12;
    slides = [...slides.slice(-1), { item, key: n, x, y }];
  }

  function end(e?: Event) {
    if (showing && e) {
      e.preventDefault();
      e.stopPropagation();
      endedAt = Date.now();
    }
    showing = false;
    slides = [];
    clearInterval(slideTimer);
    clearInterval(clockTimer);
    arm();
  }

  onMount(() => {
    const poke = (e: Event) => (showing ? end(e) : arm());
    const opts = { capture: true, passive: false } as AddEventListenerOptions;
    for (const ev of ['pointerdown', 'keydown', 'wheel', 'touchstart']) window.addEventListener(ev, poke, opts);
    // The tap that wakes the menus must not also press what's under it.
    const swallow = (e: Event) => {
      if (Date.now() - endedAt < 600) {
        e.preventDefault();
        e.stopPropagation();
      }
    };
    window.addEventListener('click', swallow, { capture: true });
    window.addEventListener('scroll', () => !showing && arm(), { capture: true, passive: true });
    arm();
    return () => {
      for (const ev of ['pointerdown', 'keydown', 'wheel', 'touchstart']) window.removeEventListener(ev, poke, opts);
      window.removeEventListener('click', swallow, { capture: true });
      clearTimeout(idleTimer);
      clearInterval(slideTimer);
      clearInterval(clockTimer);
    };
  });

  $effect(() => {
    void minutes;
    void app.playing;
    if (app.playing && showing) end();
    else if (!showing) arm();
  });

  const time = $derived(now.toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' }));
  const date = $derived(now.toLocaleDateString(locale(), { weekday: 'long', day: 'numeric', month: 'long' }));
</script>

{#if showing}
  <div class="amb" role="presentation">
    <div class="slides">
    {#each slides as s (s.key)}
      <div class="slide" style="--x: {s.x}vw; --y: {s.y}vh">
        <div class="wash" style="--tile: {tileColor(s.item.title, app.theme)}">{#if s.item.poster}<img src={s.item.poster} alt="" />{/if}</div>
        <div class="card">
          {#if s.item.poster}<img class="poster" src={s.item.poster} alt="" />{:else}<div class="poster ph" style="--tile: {tileColor(s.item.title, app.theme)}"><span translate="no">{s.item.title}</span></div>{/if}
          <div class="txt">
            <span class="kick label">From your library</span>
            <h2 translate="no">{s.item.title}</h2>
            <p class="meta">{[s.item.year, ...(s.item.genres ?? []).slice(0, 3)].filter(Boolean).join(' · ')}</p>
            {#if s.item.overview && !(app.settings?.hideSpoilers && s.item.kind === 'episode')}<p class="ov" translate="no">{s.item.overview}</p>{/if}
          </div>
        </div>
      </div>
    {/each}
    </div>
    <div class="clock">
      <b>{time}</b>
      <span>{date}</span>
      {#if music.current && music.playing}<span class="np">♪ {music.current.title} · {music.current.subtitle ?? ''}</span>{/if}
    </div>
  </div>
{/if}

<style>
  .amb {
    position: fixed;
    inset: 0;
    z-index: 95;
    background: #050506;
    color: #fff;
    overflow: hidden;
    animation: fade 1.2s ease both;
    cursor: none;
  }
  @keyframes fade { from { opacity: 0; } }
  .slides { position: absolute; inset: 0; }
  .slide { position: absolute; inset: 0; animation: slide-in 1.6s ease both; }
  .slide:not(:last-child) { animation: slide-out 1.6s ease both; }
  @keyframes slide-in { from { opacity: 0; } }
  @keyframes slide-out { to { opacity: 0; } }
  .wash { position: absolute; inset: -10%; }
  .wash { background: radial-gradient(circle at 40% 40%, color-mix(in srgb, var(--tile) 45%, transparent), transparent 70%); }
  .ph { display: grid; place-items: center; padding: 16px; text-align: center; font-weight: 700; font-size: clamp(16px, 2.2vw, 24px); background: linear-gradient(155deg, var(--tile), color-mix(in srgb, var(--tile) 35%, #000)); }
  .wash img { width: 100%; height: 100%; object-fit: cover; filter: blur(80px) saturate(1.3) brightness(0.35); }
  .card {
    position: absolute;
    left: 50%;
    top: 46%;
    display: flex;
    align-items: center;
    gap: clamp(20px, 4vw, 48px);
    width: min(88vw, 1000px);
    transform: translate(calc(-50% + var(--x)), calc(-50% + var(--y)));
    animation: drift 16s linear both;
  }
  @keyframes drift {
    from { transform: translate(calc(-50% + var(--x)), calc(-50% + var(--y))) scale(1); }
    to { transform: translate(calc(-50% + var(--x) + 1.5vw), calc(-50% + var(--y) - 1vh)) scale(1.03); }
  }
  .poster { width: clamp(130px, 26vw, 300px); aspect-ratio: 2 / 3; object-fit: cover; border-radius: 14px; box-shadow: 0 30px 80px rgba(0, 0, 0, 0.6); flex: none; }
  .txt { min-width: 0; display: flex; flex-direction: column; gap: 8px; }
  .kick { color: var(--accent-text); font-size: 12px; letter-spacing: 0.16em; }
  h2 { margin: 0; font-size: clamp(24px, 4.2vw, 48px); line-height: 1.1; }
  .meta { margin: 0; opacity: 0.6; }
  .ov { margin: 0; opacity: 0.8; line-height: 1.5; display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  .clock {
    position: absolute;
    right: calc(28px + var(--safe-right, 0px));
    bottom: calc(24px + var(--safe-bottom));
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    text-align: right;
  }
  .clock b { font-size: clamp(56px, 10vw, 104px); font-weight: 600; line-height: 1; font-variant-numeric: tabular-nums; letter-spacing: -0.02em; }
  .clock span { opacity: 0.6; margin-top: 6px; }
  .clock .np { font-size: 14px; opacity: 0.75; }
  @media (orientation: portrait) {
    .card { flex-direction: column; text-align: center; top: 40%; }
    .txt { align-items: center; }
    .ov { -webkit-line-clamp: 3; line-clamp: 3; }
  }
</style>
