<script lang="ts">
  // Someone gave you an award: the medal turns in over slow rays of light, the card unfolds under it, and the
  // air fills with something of its own for each award. It opens what the award is on, and leaves by itself.
  import { untrack } from 'svelte';
  import { cubicIn } from 'svelte/easing';
  import { awardOf, type AwardKind } from '../lib/awards.svelte';
  import { awardNews } from '../lib/awardNews.svelte';
  import { app } from '../lib/store.svelte';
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
  const leave = (_: Element) => ({ duration: still() ? 160 : 420, easing: cubicIn, css: (t: number) => `opacity: ${t}; transform: translateY(${(t - 1) * 46}px) scale(${0.94 + t * 0.06})` });
</script>

{#if now && g && n}
  {#key now.id}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="scene" class:game={a?.game} style="--a: {a?.tone[0] ?? '#ffe08a'}; --b: {a?.tone[1] ?? '#a8741a'}" role="status" inert={tv.on} out:leave onpointerenter={awardNews.hold} onpointerleave={awardNews.go} onfocusin={awardNews.hold} onfocusout={awardNews.go}>
      <span class="glow" aria-hidden="true"></span>
      <span class="rays" aria-hidden="true"><i></i></span>
      <div class="card">
        <span class="edge" aria-hidden="true"></span>
        <button class="open" onclick={awardNews.open}>
          {#if many}
            <b class="name">{now.list.length} new awards</b>
            <span class="line">See who gave them</span>
          {:else}
            <span class="say"><strong translate="no">{g.by}</strong>{' '}<span>{what}</span></span>
            <b class="name">{a?.name}</b>
            <span class="line">{a?.line}</span>
            {#if n.title}<span class="on" translate="no">{n.title}</span>{/if}
          {/if}
        </button>
        <button class="x" onclick={awardNews.close} aria-label="Close"><Icon name="x" size={17} /></button>
      </div>
      <div class="crest" aria-hidden="true">
        <svg class="wreath" viewBox="0 0 200 200">
          <defs><linearGradient id="{uid}w" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color={a?.tone[0] ?? '#ffe08a'} /><stop offset="1" stop-color={a?.tone[1] ?? '#a8741a'} /></linearGradient></defs>
          {#each wreath as l}
            <g transform="translate({l.x} {l.y}) rotate({l.deg}) scale({l.k})"><path style="--i: {l.i}" d={a?.game ? 'M0-15 5.500-3 0 13-5.500-3z' : 'M0-15C7-8 7 4 0 13-7 4-7-8 0-15z'} fill="url(#{uid}w)" /></g>
          {/each}
        </svg>
        {#if many}
          <span class="fan">{#each now.list.slice(0, 3) as x, i (i)}<span style="--n: {i - (Math.min(3, now.list.length) - 1) / 2}"><AwardArt kind={x.kind} size={74} /></span>{/each}</span>
        {:else}
          <span class="medal"><AwardArt kind={g.kind} size={104} /><span class="gleam"></span></span>
        {/if}
      </div>
      <AwardBurst kind={g.kind as AwardKind} cy={104} />
    </div>
  {/key}
{/if}

<style>
  .scene { --w: min(430px, calc(100vw - 28px)); position: fixed; z-index: 119; top: var(--safe-top); left: 50%; width: min(680px, 100vw); margin-left: calc(min(680px, 100vw) / -2); height: 400px; pointer-events: none; }
  .crest { position: absolute; left: 50%; top: 4px; width: 200px; height: 200px; margin-left: -100px; display: grid; place-items: center; perspective: 700px; }
  .glow { position: absolute; left: 50%; top: -96px; width: 400px; height: 400px; margin-left: -200px; border-radius: 50%; background: radial-gradient(closest-side, color-mix(in srgb, var(--a) 46%, transparent), color-mix(in srgb, var(--b) 24%, transparent) 46%, transparent); animation: bloom 1.3s var(--ease) both; }
  .rays { position: absolute; left: 50%; top: -106px; width: 420px; height: 420px; margin-left: -210px; animation: bloom 1.5s 0.1s var(--ease) both; }
  .rays i { position: absolute; inset: 0; border-radius: 50%; background: repeating-conic-gradient(from 0deg, transparent 0deg 7deg, color-mix(in srgb, var(--a) 40%, transparent) 11deg 12deg, transparent 16deg 24deg); -webkit-mask: radial-gradient(closest-side, #000 20%, rgba(0, 0, 0, 0.35) 55%, transparent 96%); mask: radial-gradient(closest-side, #000 20%, rgba(0, 0, 0, 0.35) 55%, transparent 96%); animation: turn 48s linear infinite; }

  .card { position: absolute; left: 50%; top: 104px; width: var(--w); margin-left: calc(var(--w) / -2); pointer-events: auto; border-radius: 24px; background: radial-gradient(90% 120% at 50% 0%, color-mix(in srgb, var(--b) 52%, #100c14), #100c14 78%); color: #fff; box-shadow: 0 26px 70px rgba(0, 0, 0, 0.62), 0 0 60px color-mix(in srgb, var(--a) 15%, transparent); animation: unfold 0.85s 0.34s cubic-bezier(0.2, 0.9, 0.2, 1) both; }
  .game .card { border-radius: 10px; }
  /* A metal edge, and a hairline inside it. */
  .edge { position: absolute; inset: 0; border-radius: inherit; pointer-events: none; }
  .edge::before { content: ''; position: absolute; inset: 0; border-radius: inherit; padding: 1.5px; background: linear-gradient(115deg, var(--b), var(--a) 22%, var(--b) 44%, color-mix(in srgb, var(--a) 80%, #fff) 60%, var(--b) 84%, var(--a)); -webkit-mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0); -webkit-mask-composite: xor; mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0); mask-composite: exclude; }
  .edge::after { content: ''; position: absolute; inset: 7px; border-radius: 17px; border: 1px solid color-mix(in srgb, var(--a) 26%, transparent); -webkit-mask: linear-gradient(90deg, #000 30%, transparent 36% 64%, #000 70%); mask: linear-gradient(90deg, #000 30%, transparent 36% 64%, #000 70%); }
  .game .edge::after { border-radius: 5px; }
  .open { display: grid; justify-items: center; gap: 3px; width: 100%; padding: 76px 30px 24px; text-align: center; border-radius: inherit; color: inherit; }
  .open > * { animation: rise 0.7s var(--ease) both; }
  .say { font-size: 14.5px; line-height: 1.35; color: rgba(255, 255, 255, 0.78); animation-delay: 0.62s !important; overflow-wrap: anywhere; }
  .say strong { color: #fff; font-weight: 700; }
  .name { font-size: 29px; line-height: 1.16; font-weight: 800; letter-spacing: -0.022em; padding: 1px 3px 3px; color: transparent; background: linear-gradient(100deg, var(--a) 0 38%, #fff 50%, var(--a) 62% 100%) 100% 0 / 280% 100%; -webkit-background-clip: text; background-clip: text; animation: rise 0.7s 0.7s var(--ease) both, sheen 1.9s 1.15s ease-in-out both !important; }
  .line { font-size: 15px; line-height: 1.4; color: rgba(255, 255, 255, 0.86); animation-delay: 0.8s !important; }
  .on { max-width: 100%; margin-top: 9px; padding-top: 10px; font-size: 13px; color: rgba(255, 255, 255, 0.6); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; border-top: 1px solid color-mix(in srgb, var(--a) 30%, transparent); animation-delay: 0.9s !important; }
  .x { position: absolute; top: 8px; right: 8px; display: grid; place-items: center; width: 44px; height: 44px; border-radius: 50%; color: rgba(255, 255, 255, 0.55); transition: color 0.2s; }
  @media (hover: hover) { .x:hover { color: #fff; } }

  .wreath { position: absolute; inset: 0; overflow: visible; filter: drop-shadow(0 2px 5px rgba(0, 0, 0, 0.5)); }
  .wreath path { transform-origin: 0 13px; animation: grow 0.6s calc(0.42s + var(--i) * 0.06s) cubic-bezier(0.3, 1.5, 0.5, 1) both; }
  .medal { position: relative; display: block; filter: drop-shadow(0 10px 18px rgba(0, 0, 0, 0.55)); animation: arrive 1.15s cubic-bezier(0.16, 1, 0.3, 1) both, float 4.5s 1.2s ease-in-out infinite; }
  .gleam { position: absolute; inset: 1px; border-radius: 50%; overflow: hidden; }
  .game .gleam { border-radius: 0; clip-path: polygon(50% 0, 92% 25%, 92% 75%, 50% 100%, 8% 75%, 8% 25%); }
  .gleam::after { content: ''; position: absolute; inset: -20%; background: linear-gradient(112deg, transparent 42%, rgba(255, 255, 255, 0.75) 50%, transparent 58%); animation: gleam 1.15s 0.95s ease-in-out both; }
  .fan { display: flex; filter: drop-shadow(0 10px 18px rgba(0, 0, 0, 0.55)); animation: arrive 1.15s cubic-bezier(0.16, 1, 0.3, 1) both; }
  .fan span { margin: 0 -11px; transform: translateY(calc(var(--n) * var(--n) * 9px)) rotate(calc(var(--n) * 11deg)); }

  @keyframes arrive { from { transform: translateY(-96px) scale(0.35) rotateY(-540deg); opacity: 0; } 30% { opacity: 1; } to { transform: none; } }
  @keyframes float { 50% { transform: translateY(-4px) rotateY(9deg); } }
  @keyframes grow { from { transform: scale(0); opacity: 0; } }
  @keyframes unfold { from { clip-path: inset(0 50% 62% 50% round 24px); opacity: 0; transform: translateY(-14px); } 25% { opacity: 1; } to { clip-path: inset(-80px -80px -100px -80px round 24px); transform: none; } }
  @keyframes rise { from { transform: translateY(13px); opacity: 0; } }
  @keyframes sheen { from { background-position: 100% 0; } to { background-position: 0 0; } }
  @keyframes gleam { from { transform: translateX(-90%); } to { transform: translateX(90%); } }
  @keyframes bloom { from { transform: scale(0.2); opacity: 0; } }
  @keyframes turn { to { transform: rotate(360deg); } }
  @media (max-width: 480px) { .name { font-size: 26px; } .open { padding-inline: 20px; } }

  /* Without motion it simply fades in. */
  :global(html.reduce-motion) .scene { animation: seen 0.2s both; }
  :global(html.reduce-motion) .scene :global(*), :global(html.reduce-motion) .scene :global(*::after) { animation: none !important; }
  :global(html.reduce-motion) .gleam { display: none; }
  @media (prefers-reduced-motion: reduce) { .scene { animation: seen 0.2s both; } .scene :global(*), .scene :global(*::after) { animation: none !important; } .gleam { display: none; } }
  @keyframes seen { from { opacity: 0; } }
</style>
