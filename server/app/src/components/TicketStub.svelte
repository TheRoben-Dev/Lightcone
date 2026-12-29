<script lang="ts">
  // A printed ticket stub (desktop Ui/CinemaArt.cs TicketStub + Ui/TicketTear.cs): poster on the
  // left, a perforation, the cinema's name, title, date, runtime, seat, admission number and stars
  // on paper. print() slides it out of a slot; tear() stamps it ADMITTED, then the poster half rips
  // off along the perforation with a ragged edge, curls over to show the back of the paper and
  // drops away under gravity while the half you keep recoils and floats off.
  import { locale } from '../lib/i18n.svelte';
  import type { Ticket } from '../lib/api';
  import { app } from '../lib/store.svelte';

  // brief: the day without the clock time, for tickets in a list. An empty `when` or a 0 number
  // (watched, but nobody knows when) leaves that part off.
  let { ticket, stars = ticket.stars, small = false, brief = false }: { ticket: Ticket; stars?: number; small?: boolean; brief?: boolean } = $props();

  let root: HTMLDivElement;
  let left: HTMLDivElement;
  let right: HTMLDivElement;
  let stamp = $state(false);
  let printing = $state(false);
  let torn = $state(false);

  const reduce = () => document.documentElement.classList.contains('reduce-motion');

  // The rip: the same wandering line for both halves so they fit together, in % of height.
  const TEAR = 36; // % of width where the perforation runs
  const rip = (() => {
    let seed = ticket.number * 9301 + 49297;
    const rnd = () => ((seed = (seed * 9301 + 49297) % 233280) / 233280);
    const pts: [number, number][] = [];
    for (let y = 0; y <= 100; y += 2.5) pts.push([TEAR + (rnd() - 0.5) * 1.3 + (rnd() - 0.5) * 0.5, y]);
    return pts;
  })();
  const leftClip = $derived(torn
    ? `polygon(0 0, ${rip.map(([x, y]) => `${x}% ${y}%`).join(', ')}, 0 100%)`
    : `polygon(0 0, ${TEAR}% 0, ${TEAR}% 100%, 0 100%)`);
  // The back of the poster half is mirrored (it faces the other way): same shape, flipped.
  const leftBackClip = $derived(`polygon(100% 0, ${rip.map(([x, y]) => `${100 - x}% ${y}%`).join(', ')}, 100% 100%)`);
  const rightClip = $derived(torn
    ? `polygon(${rip.map(([x, y]) => `${x}% ${y}%`).join(', ')}, 100% 100%, 100% 0)`
    : `polygon(${TEAR}% 0, 100% 0, 100% 100%, ${TEAR}% 100%)`);

  const when = $derived(new Date(ticket.when));
  const dateText = $derived(
    (ticket.when
      ? when.toLocaleDateString(locale(), { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) +
        (brief || ticket.marked ? '' : '  ·  ' + when.toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' }))
      : 'Some other time') + (ticket.runtime ? `  ·  ${fmtRuntime(ticket.runtime)}` : ''),
  );
  const light = $derived(app.theme.light);

  function fmtRuntime(s: number) {
    const m = Math.round(s / 60);
    return m >= 60 ? `${Math.floor(m / 60)} h ${m % 60} min` : `${m} min`;
  }

  /** Slides the stub up out of the "printer". */
  export function print() {
    if (reduce()) return;
    printing = true;
    root.animate([{ clipPath: 'inset(100% 0 0 0)', transform: 'translateY(40%)' }, { clipPath: 'inset(0 0 0 0)', transform: 'translateY(0)' }], {
      duration: 1200,
      easing: 'cubic-bezier(0.22, 1, 0.36, 1)',
    }).finished.then(() => (printing = false));
  }

  /** The usher tears the ticket. Resolves when both halves are gone. */
  export async function tear(): Promise<void> {
    if (reduce()) {
      stamp = true;
      await new Promise((r) => setTimeout(r, 700));
      return;
    }
    stamp = true;
    // The press: the stub gives a little under the stamp.
    await root.animate([{ transform: 'scale(1)' }, { transform: 'scale(0.985)' }, { transform: 'scale(1)' }], { duration: 380, easing: 'cubic-bezier(0.3, 0, 0.2, 1)' }).finished;
    await new Promise((r) => setTimeout(r, 260));
    torn = true;
    const w = root.clientWidth;
    // The poster half: tugs, curls toward you about the rip, turns over and falls.
    const a = left.animate(
      [
        { transform: 'translate3d(0,0,0) rotateY(0deg) rotateZ(0deg)', offset: 0 },
        { transform: `translate3d(${-w * 0.03}px, 2px, 20px) rotateY(-18deg) rotateZ(-2deg)`, offset: 0.18, easing: 'cubic-bezier(0.2, 0.6, 0.3, 1)' },
        { transform: `translate3d(${-w * 0.12}px, ${w * 0.04}px, 120px) rotateY(-110deg) rotateZ(-9deg)`, offset: 0.48, easing: 'cubic-bezier(0.5, 0, 0.9, 0.6)' },
        { transform: `translate3d(${-w * 0.2}px, ${window.innerHeight}px, 60px) rotateY(-200deg) rotateZ(-28deg)`, offset: 1 },
      ],
      { duration: 1500, fill: 'forwards' },
    );
    // The half you keep: recoils from the tug, then floats off.
    const b = right.animate(
      [
        { transform: 'translate3d(0,0,0) rotate(0deg)', opacity: 1, offset: 0 },
        { transform: `translate3d(${w * 0.025}px, -3px, 0) rotate(1.6deg)`, opacity: 1, offset: 0.16, easing: 'cubic-bezier(0.2, 0.7, 0.3, 1)' },
        { transform: `translate3d(${w * 0.02}px, -2px, 0) rotate(1.2deg)`, opacity: 1, offset: 0.55, easing: 'cubic-bezier(0.6, 0, 0.8, 0.4)' },
        { transform: `translate3d(${w * 0.06}px, -60px, 0) rotate(3deg)`, opacity: 0, offset: 1 },
      ],
      { duration: 1700, fill: 'forwards' },
    );
    await Promise.all([a.finished, b.finished]);
  }
</script>

<div class="stub" class:brief class:small class:light class:printing class:torn bind:this={root} style="--tear: {TEAR}%">
  <div class="half left" bind:this={left}>
    <div class="face front" style="clip-path: {leftClip}">
      <div class="poster">
        {#if ticket.poster}<img src={ticket.poster} alt="" loading="lazy" decoding="async" />{:else}<span translate="no">{ticket.title}</span>{/if}
      </div>
    </div>
    <div class="face back" style="clip-path: {leftBackClip}"></div>
  </div>
  <div class="half right" bind:this={right}>
    <div class="face front" style="clip-path: {rightClip}">
      <div class="info">
        <div class="house">LIGHTCONE CINEMA · ADMIT ONE</div>
        <div class="title" translate="no">{ticket.title}{ticket.year ? ` (${ticket.year})` : ''}</div>
        <div class="line">{dateText}</div>
        {#if ticket.seat}<div class="seat">{ticket.seat.toUpperCase()}</div>{/if}
        <div class="stars" aria-label="{stars} of 5 stars">
          {#each [1, 2, 3, 4, 5] as n}
            <svg viewBox="0 0 24 24" class:on={n <= stars}><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.4l-5.9 3.2 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
          {/each}
        </div>
        {#if ticket.number}<div class="no">No. {String(ticket.number).padStart(6, '0')}</div>{/if}
      </div>
      {#if stamp}<div class="stamp">ADMITTED</div>{/if}
    </div>
  </div>
  {#if !torn}
    <div class="perf" aria-hidden="true"></div>
  {/if}
</div>

<style>
  .stub {
    --paper: #f5ebd7;
    --paper-back: #ece2cc;
    --ink: #2a1f1a;
    position: relative;
    width: min(760px, 100%);
    aspect-ratio: 760 / 290;
    perspective: 1100px;
    container-type: inline-size;
  }
  /* A filter would flatten the 3D tear, so the shadow goes once the halves part. */
  .stub:not(.torn) {
    filter: drop-shadow(0 18px 30px rgba(0, 0, 0, 0.45));
  }
  .stub.small {
    width: min(520px, 100%);
  }
  .stub.brief {
    width: 100%;
  }
  /* A page full of tickets: no layer each, and a lighter shadow. */
  .stub.brief:not(.torn) {
    filter: drop-shadow(0 6px 10px rgba(0, 0, 0, 0.35));
  }
  .brief .house {
    white-space: nowrap;
  }
  .brief .title {
    flex: none;
  }
  .brief .half {
    will-change: auto;
  }
  .stub.light {
    --paper: color-mix(in srgb, var(--panel) 70%, white);
    --paper-back: color-mix(in srgb, var(--panel) 85%, white);
  }
  .half {
    position: absolute;
    inset: 0;
    transform-style: preserve-3d;
    transform-origin: var(--tear) 50%;
    will-change: transform;
  }
  .face {
    position: absolute;
    inset: 0;
    border-radius: clamp(6px, 1.4cqw, 12px);
    background: var(--paper);
    backface-visibility: hidden;
    -webkit-backface-visibility: hidden;
    /* Real cut-outs at both ends of the perforation. */
    --r: clamp(6px, 1.3cqw, 10px);
    -webkit-mask: radial-gradient(circle at var(--tear) 0, transparent var(--r), #000 calc(var(--r) + 0.5px)),
      radial-gradient(circle at var(--tear) 100%, transparent var(--r), #000 calc(var(--r) + 0.5px));
    -webkit-mask-composite: source-in;
    mask: radial-gradient(circle at var(--tear) 0, transparent var(--r), #000 calc(var(--r) + 0.5px)),
      radial-gradient(circle at var(--tear) 100%, transparent var(--r), #000 calc(var(--r) + 0.5px));
    mask-composite: intersect;
    /* Paper: a whisper of fibre and a soft sheen. */
    background-image:
      radial-gradient(120% 90% at 20% 10%, rgba(255, 255, 255, 0.35), transparent 60%),
      repeating-linear-gradient(97deg, rgba(0, 0, 0, 0.012) 0 2px, transparent 2px 5px);
  }
  .face.back {
    transform: rotateY(180deg);
    --tear-m: calc(100% - var(--tear));
    -webkit-mask: radial-gradient(circle at var(--tear-m) 0, transparent var(--r), #000 calc(var(--r) + 0.5px)),
      radial-gradient(circle at var(--tear-m) 100%, transparent var(--r), #000 calc(var(--r) + 0.5px));
    -webkit-mask-composite: source-in;
    mask: radial-gradient(circle at var(--tear-m) 0, transparent var(--r), #000 calc(var(--r) + 0.5px)),
      radial-gradient(circle at var(--tear-m) 100%, transparent var(--r), #000 calc(var(--r) + 0.5px));
    mask-composite: intersect;
    background-color: var(--paper-back);
  }
  .poster {
    position: absolute;
    left: 1.9%;
    top: 4.8%;
    bottom: 4.8%;
    aspect-ratio: 2 / 3;
    border-radius: clamp(3px, 0.8cqw, 6px);
    overflow: hidden;
    background: color-mix(in srgb, var(--accent) 30%, #222);
    display: grid;
    place-items: center;
  }
  .poster img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
  .poster span {
    padding: 8px;
    color: #fff;
    font-weight: 700;
    font-size: 3cqw;
    text-align: center;
  }
  .info {
    position: absolute;
    left: calc(var(--tear) + 3%);
    right: 2.5%;
    top: 0;
    bottom: 0;
    padding: 4.5cqw 0 0;
    color: var(--ink);
    display: flex;
    flex-direction: column;
  }
  .house {
    font-size: max(9px, 1.85cqw);
    font-weight: 700;
    letter-spacing: 0.08em;
    color: color-mix(in srgb, var(--accent) 80%, black);
    padding-bottom: 1.2cqw;
    border-bottom: 2px solid color-mix(in srgb, var(--accent) 60%, transparent);
  }
  .title {
    margin-top: 2.2cqw;
    font-size: max(14px, 3.9cqw);
    font-weight: 700;
    line-height: 1.12;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
  .line {
    margin-top: 1.8cqw;
    font-size: max(10px, 2.2cqw);
    opacity: 0.8;
  }
  .seat {
    margin-top: 1cqw;
    font-size: max(10px, 2.2cqw);
    font-weight: 600;
    letter-spacing: 0.04em;
  }
  .stars {
    margin-top: 1.6cqw;
    display: flex;
    gap: 0.9cqw;
  }
  .stars svg {
    width: max(13px, 3cqw);
    height: max(13px, 3cqw);
    fill: rgba(42, 31, 26, 0.16);
    transition: fill 0.25s, transform 0.3s var(--ease);
  }
  .stars svg.on {
    fill: var(--accent);
    transform: scale(1.06);
  }
  .no {
    position: absolute;
    right: 0;
    bottom: 3cqw;
    font-size: max(9px, 1.85cqw);
    opacity: 0.55;
    font-variant-numeric: tabular-nums;
  }
  .perf {
    position: absolute;
    left: calc(var(--tear) - 1px);
    top: 5%;
    bottom: 5%;
    width: 2px;
    background: repeating-linear-gradient(to bottom, rgba(42, 31, 26, 0.35) 0 6px, transparent 6px 12px);
    pointer-events: none;
  }
  .stamp {
    position: absolute;
    right: 6cqw;
    top: 52%;
    padding: 0.6cqw 2cqw;
    border: 3px solid color-mix(in srgb, var(--accent) 90%, black);
    border-radius: 6px;
    color: color-mix(in srgb, var(--accent) 90%, black);
    font-size: max(16px, 3.9cqw);
    font-weight: 800;
    letter-spacing: 0.06em;
    rotate: -8deg;
    opacity: 0.85;
    mix-blend-mode: multiply;
    animation: stamp 0.34s cubic-bezier(0.2, 0.9, 0.3, 1.2) both;
  }
  @keyframes stamp {
    from { transform: scale(1.8); opacity: 0; }
    to { transform: scale(1); opacity: 0.85; }
  }
</style>
