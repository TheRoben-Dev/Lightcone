<script lang="ts">
  // Someone gave you an award: the medal turns in over slow rays of light, a small card unfolds beside it, and
  // the air round it fills with something of its own for each award. It opens what the award is on, and leaves
  // by itself. It stays out of the way: in the corner, or a strip under a phone's header, and only the card
  // itself takes clicks; the light and the pieces let everything through, and it never takes the focus.
  import { untrack } from 'svelte';
  import { cubicIn } from 'svelte/easing';
  import { awardOf, type AwardKind } from '../lib/awards.svelte';
  import { awardNews } from '../lib/awardNews.svelte';
  import { app } from '../lib/store.svelte';
  import { cards } from '../lib/party.svelte';
  import { still } from '../lib/motion';
  import { tv } from '../lib/tv';
  import AwardArt from './AwardArt.svelte';
  import AwardBurst from './AwardBurst.svelte';
  import Icon from './Icon.svelte';

  const uid = $props.id();
  $effect(() => untrack(() => awardNews.listen()));
  // After a film, what waited for it.
  $effect(() => { if (!app.playing) untrack(() => awardNews.next()); });
  const now = $derived(app.playing ? null : awardNews.shown);
  const g = $derived(now?.list[0]);
  const n = $derived(g?.on);
  const many = $derived((now?.list.length ?? 0) > 1);
  const a = $derived(g ? awardOf(g.kind) : undefined);
  const what = $derived(n?.about === 'clip' ? 'gave your clip an award' : n?.about === 'screenshot' ? 'gave your screenshot an award' : n?.about === 'review' ? 'gave your review an award' : 'gave your comment an award');

  // A wreath around the medal: laurel for the cinema awards, cut shards for the game ones.
  const wreath = [1, -1].flatMap((side) => Array.from({ length: 8 }, (_, i) => {
    const turn = (22 + i * 16.5) * (Math.PI / 180), r = 69 - i * 0.7;
    return { x: 100 + side * Math.sin(turn) * r, y: 100 + Math.cos(turn) * r, deg: side * (180 - (22 + i * 16.5) - 62), k: 1 - Math.abs(i - 3) * 0.07, i };
  }));
  // A finger can push it off to the side. Up and down still scrolls the page under it.
  let from: number | null = null, pushed = false;
  let dx = $state(0), held = $state(false);
  $effect(() => { void now?.id; dx = 0; });
  const down = (e: PointerEvent) => { pushed = false; if (e.pointerType !== 'mouse') from = e.clientX; };
  const move = (e: PointerEvent) => {
    if (from === null) return;
    if (Math.abs(e.clientX - from) > 8) held = pushed = true;
    if (held) dx = e.clientX - from;
  };
  const up = () => {
    if (held && Math.abs(dx) > 60) { dx = Math.sign(dx) * innerWidth; awardNews.close(); } else dx = 0;
    from = null;
    held = false;
  };
  const leave = (_: Element) => ({ duration: still() ? 160 : 420, easing: cubicIn, css: (t: number) => `opacity: ${t}; transform: translateY(${(1 - t) * (app.size === 'compact' ? -24 : 24)}px) scale(${0.94 + t * 0.06})` });
</script>

{#if now && g && n}
  {#key now.id}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="scene" class:game={a?.game} style="--a: {a?.tone[0] ?? '#ffe08a'}; --b: {a?.tone[1] ?? '#a8741a'}" class:strip={app.size === 'compact'} class:above={!!cards.shown[0]} class:held style:translate="{dx}px" role="status" inert={tv.on} out:leave onpointerenter={awardNews.hold} onpointerleave={awardNews.go} onfocusin={awardNews.hold} onfocusout={awardNews.go}>
      <span class="glow" aria-hidden="true"></span>
      <span class="rays" aria-hidden="true"><i></i></span>
      <!-- svelte-ignore a11y_no_static_element_interactions -->
      <div class="card" onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up}>
        <span class="edge" aria-hidden="true"></span>
        <button class="open" onclick={() => { if (!pushed) awardNews.open(); }}>
          {#if many}
            <b class="name">{now.list.length} new awards</b>
            <span class="line">See who gave them</span>
          {:else}
            <span class="say"><strong translate="no">{g.by}</strong>{' '}<span>{what}</span></span>
            <b class="name">{a?.name}</b>
            {#if n.title}<span class="on" translate="no">{n.title}</span>{/if}
          {/if}
        </button>
        <button class="x" onclick={awardNews.close} aria-label="Close"><Icon name="x" size={15} /></button>
      </div>
      <div class="crest" aria-hidden="true">
        <svg class="wreath" viewBox="0 0 200 200">
          <defs><linearGradient id="{uid}w" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color={a?.tone[0] ?? '#ffe08a'} /><stop offset="1" stop-color={a?.tone[1] ?? '#a8741a'} /></linearGradient></defs>
          {#each wreath as l}
            <g transform="translate({l.x} {l.y}) rotate({l.deg}) scale({l.k})"><path style="--i: {l.i}" d={a?.game ? 'M0-15 5.500-3 0 13-5.500-3z' : 'M0-15C7-8 7 4 0 13-7 4-7-8 0-15z'} fill="url(#{uid}w)" /></g>
          {/each}
        </svg>
        {#if many}
          <span class="fan">{#each now.list.slice(0, 3) as x, i (i)}<span style="--n: {i - (Math.min(3, now.list.length) - 1) / 2}"><AwardArt kind={x.kind} size={50} /></span>{/each}</span>
        {:else}
          <span class="medal"><AwardArt kind={g.kind} size={74} /><span class="gleam"></span></span>
        {/if}
      </div>
      <AwardBurst kind={g.kind as AwardKind}  />
    </div>
  {/key}
{/if}

<style>
  /* --x, --y: the middle of the medal. */
  .scene { --x: 136px; --y: 170px; position: fixed; z-index: 119; right: var(--safe-right); bottom: var(--safe-bottom); width: 460px; height: 240px; pointer-events: none; transition: translate 0.25s var(--ease); }
  .scene.held { transition: none; }
  .scene.above { bottom: calc(96px + var(--safe-bottom)); }
  .scene.strip { --x: 58px; --y: 58px; left: 0; right: 0; bottom: auto; top: calc(48px + var(--safe-top)); width: auto; height: 190px; }
  .scene.strip.above { top: calc(92px + var(--safe-top)); }
  .crest { position: absolute; left: calc(var(--x) - 68px); top: calc(var(--y) - 68px); width: 136px; height: 136px; display: grid; place-items: center; perspective: 600px; }
  .glow, .rays { position: absolute; left: calc(var(--x) - 120px); top: calc(var(--y) - 120px); width: 240px; height: 240px; }
  .glow { border-radius: 50%; background: radial-gradient(closest-side, color-mix(in srgb, var(--a) 40%, transparent), color-mix(in srgb, var(--b) 22%, transparent) 46%, transparent); animation: bloom 1.3s var(--ease) both; }
  .rays { animation: bloom 1.5s 0.1s var(--ease) both; }
  .rays i { position: absolute; inset: 0; border-radius: 50%; background: repeating-conic-gradient(from 0deg, transparent 0deg 7deg, color-mix(in srgb, var(--a) 40%, transparent) 11deg 12deg, transparent 16deg 24deg); -webkit-mask: radial-gradient(closest-side, #000 20%, rgba(0, 0, 0, 0.35) 55%, transparent 96%); mask: radial-gradient(closest-side, #000 20%, rgba(0, 0, 0, 0.35) 55%, transparent 96%); animation: turn 48s linear infinite; }

  .card { position: absolute; right: 20px; top: calc(var(--y) - 50px); width: 364px; min-height: 100px; display: grid; align-items: center; pointer-events: auto; touch-action: pan-y; border-radius: 20px; background: radial-gradient(75% 150% at 12% 50%, color-mix(in srgb, var(--b) 54%, #100c14), #100c14 88%); color: #fff; box-shadow: 0 16px 44px rgba(0, 0, 0, 0.55), 0 0 40px color-mix(in srgb, var(--a) 12%, transparent); animation: unfold 0.8s 0.3s cubic-bezier(0.2, 0.9, 0.2, 1) both; }
  .strip .card { left: 12px; right: 12px; top: calc(var(--y) - 40px); width: auto; min-height: 80px; border-radius: 17px; }
  .strip .crest { scale: 0.8; }
  .strip .on { display: none; }
  .game .card, .game.strip .card { border-radius: 9px; }
  /* A metal edge. */
  .edge { position: absolute; inset: 0; border-radius: inherit; pointer-events: none; padding: 1.5px; background: linear-gradient(115deg, var(--b), var(--a) 22%, var(--b) 44%, color-mix(in srgb, var(--a) 80%, #fff) 60%, var(--b) 84%, var(--a)); -webkit-mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0); -webkit-mask-composite: xor; mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0); mask-composite: exclude; }
  .open { display: grid; align-content: center; gap: 1px; width: 100%; height: 100%; min-height: 100px; padding: 12px 42px 12px 116px; text-align: left; border-radius: inherit; color: inherit; }
  .strip .open { min-height: 80px; padding: 9px 40px 9px 100px; }
  .strip .say { font-size: 13px; }
  .strip .name { font-size: 19px; }
  .open > * { min-width: 0; animation: rise 0.7s var(--ease) both; }
  .say { font-size: 13.5px; line-height: 1.3; color: rgba(255, 255, 255, 0.78); animation-delay: 0.55s !important; overflow-wrap: anywhere; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; overflow: hidden; }
  .say strong { color: #fff; font-weight: 700; }
  .name { justify-self: start; max-width: 100%; font-size: 20.5px; line-height: 1.2; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 800; letter-spacing: -0.018em; padding: 0 2px 2px 0; color: transparent; background: linear-gradient(100deg, var(--a) 0 38%, #fff 50%, var(--a) 62% 100%) 100% 0 / 280% 100%; -webkit-background-clip: text; background-clip: text; animation: rise 0.7s 0.62s var(--ease) both, sheen 1.9s 1.05s ease-in-out both !important; }
  .line, .on { font-size: 13px; line-height: 1.35; color: rgba(255, 255, 255, 0.64); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; animation-delay: 0.7s !important; }
  .x { position: absolute; top: 0; right: 0; display: grid; place-items: center; width: 44px; height: 44px; border-radius: 50%; color: rgba(255, 255, 255, 0.6); transition: color 0.2s; }
  @media (hover: hover) { .x:hover { color: #fff; } }

  .wreath { position: absolute; inset: 0; overflow: visible; filter: drop-shadow(0 2px 5px rgba(0, 0, 0, 0.5)); }
  .wreath path { transform-origin: 0 13px; animation: grow 0.6s calc(0.42s + var(--i) * 0.06s) cubic-bezier(0.3, 1.5, 0.5, 1) both; }
  .medal { position: relative; display: block; filter: drop-shadow(0 10px 18px rgba(0, 0, 0, 0.55)); animation: arrive 1.15s cubic-bezier(0.16, 1, 0.3, 1) both, float 4.5s 1.2s ease-in-out infinite; }
  .gleam { position: absolute; inset: 1px; border-radius: 50%; overflow: hidden; }
  .game .gleam { border-radius: 0; clip-path: polygon(50% 0, 92% 25%, 92% 75%, 50% 100%, 8% 75%, 8% 25%); }
  .gleam::after { content: ''; position: absolute; inset: -20%; background: linear-gradient(112deg, transparent 42%, rgba(255, 255, 255, 0.75) 50%, transparent 58%); animation: gleam 1.15s 0.95s ease-in-out both; }
  .fan { display: flex; filter: drop-shadow(0 10px 18px rgba(0, 0, 0, 0.55)); animation: arrive 1.15s cubic-bezier(0.16, 1, 0.3, 1) both; }
  .fan span { margin: 0 -13px; transform: translateY(calc(var(--n) * var(--n) * 9px)) rotate(calc(var(--n) * 11deg)); }

  @keyframes arrive { from { transform: translateY(-44px) scale(0.35) rotateY(-540deg); opacity: 0; } 30% { opacity: 1; } to { transform: none; } }
  @keyframes float { 50% { transform: translateY(-4px) rotateY(9deg); } }
  @keyframes grow { from { transform: scale(0); opacity: 0; } }
  @keyframes unfold { from { clip-path: inset(0 84% 0 0 round 20px); opacity: 0; } 25% { opacity: 1; } to { clip-path: inset(-60px -60px -60px -60px round 20px); } }
  @keyframes rise { from { transform: translateX(-10px); opacity: 0; } }
  @keyframes sheen { from { background-position: 100% 0; } to { background-position: 0 0; } }
  @keyframes gleam { from { transform: translateX(-90%); } to { transform: translateX(90%); } }
  @keyframes bloom { from { transform: scale(0.2); opacity: 0; } }
  @keyframes turn { to { transform: rotate(360deg); } }

  /* Without motion it simply fades in. */
  :global(html.reduce-motion) .scene { animation: seen 0.2s both; }
  :global(html.reduce-motion) .scene :global(*), :global(html.reduce-motion) .scene :global(*::after) { animation: none !important; }
  :global(html.reduce-motion) .gleam { display: none; }
  @media (prefers-reduced-motion: reduce) { .scene { animation: seen 0.2s both; } .scene :global(*), .scene :global(*::after) { animation: none !important; } .gleam { display: none; } }
  @keyframes seen { from { opacity: 0; } }
</style>
