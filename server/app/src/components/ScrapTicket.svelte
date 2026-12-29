<script lang="ts">
  // A ticket stuck into the diary: taped down a little crooked, with your note on a slip of paper
  // under it and sometimes a word pencilled beside it. Where it sits is worked out from the ticket
  // itself, so a page looks the same every time you open it.
  import { locale } from '../lib/i18n.svelte';
  import type { Ticket } from '../lib/api';
  import TicketStub from './TicketStub.svelte';

  let { ticket: t, onclick, note = true, scribble = '', loose = 1 }: { ticket: Ticket; onclick: () => void; note?: boolean; scribble?: string; loose?: number } = $props();

  /** The n-th "random" number (0 to 1) of this ticket. */
  function r(n: number) {
    let h = 2166136261;
    for (const c of `${n}:${t.itemId}#${t.number}`) h = Math.imul(h ^ c.charCodeAt(0), 16777619);
    h = Math.imul(h ^ (h >>> 15), 2246822519);
    h = Math.imul(h ^ (h >>> 13), 3266489917);
    return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
  }
  const span = (n: number, from: number, to: number) => from + r(n) * (to - from);
  const tilt = $derived(span(1, 0.7, 2.9) * (r(2) < 0.5 ? -1 : 1) * loose);
  const place = $derived(
    `--tilt: ${tilt.toFixed(2)}deg; --x: ${(span(3, -7, 7) * loose).toFixed(1)}px; --y: ${(span(4, 0, 20) * loose).toFixed(1)}px; --size: ${span(5, 93, 100).toFixed(1)}%; ` +
      `--slip: ${span(6, -2.4, 2.4).toFixed(2)}deg; --slip-x: ${span(7, 3, 20).toFixed(1)}%; --say: ${span(8, -9, -3).toFixed(1)}deg`,
  );
  // One strip over the top, or one across two opposite corners.
  const tape = $derived(
    r(9) < 0.5
      ? [{ x: span(10, 38, 62), y: 0, a: span(11, -5, 5), c: r(12) < 0.3 }]
      : r(13) < 0.5
        ? [{ x: 2, y: 5, a: -42, c: r(12) < 0.3 }, { x: 98, y: 95, a: -40, c: r(12) < 0.3 }]
        : [{ x: 98, y: 5, a: 41, c: r(12) < 0.3 }, { x: 2, y: 95, a: 43, c: r(12) < 0.3 }],
  );
</script>

<button class="scrap" style={place} {onclick} aria-label={t.when ? `${t.title}, ${new Date(t.when).toLocaleDateString(locale())}` : t.title}>
  <span class="stuck">
    <TicketStub ticket={t} brief />
    {#each tape as p}<span class="tape" class:tint={p.c} style="left: {p.x}%; top: {p.y}%; rotate: {p.a}deg"></span>{/each}
    {#if scribble}<span class="scribble hand">{scribble}</span>{/if}
  </span>
  {#if note && t.note}<span class="slip hand" translate="no">{t.note}</span>{/if}
</button>

<style>
  .scrap {
    display: block;
    width: 100%;
    text-align: left;
    border-radius: var(--radius);
  }
  .stuck {
    position: relative;
    z-index: 1;
    display: block;
    width: var(--size);
    margin: 0 auto;
    translate: var(--x) var(--y);
    rotate: var(--tilt);
    transition: rotate 0.35s var(--ease), scale 0.35s var(--ease);
  }
  .scrap:hover .stuck,
  .scrap:global(.pad-focus) .stuck {
    rotate: 0deg;
    scale: 1.015;
  }
  .scrap:active .stuck {
    scale: 0.985;
  }
  /* The remote's ring goes round the ticket itself, not the space it was stuck in. */
  .scrap:global(.pad-focus) {
    outline: none !important;
    box-shadow: none;
  }
  .scrap:global(.pad-focus) .stuck {
    border-radius: 10px;
    outline: 3px solid var(--accent);
    outline-offset: 3px;
    box-shadow: 0 0 0 7px rgba(var(--accent-rgb), 0.18), 0 10px 30px -8px rgba(var(--accent-rgb), 0.6);
  }
  /* Matte paper tape: lets the ticket through a little, with torn short ends. */
  .tape {
    position: absolute;
    width: clamp(58px, 21%, 84px);
    height: 20px;
    translate: -50% -50%;
    background:
      linear-gradient(90deg, rgba(255, 255, 255, 0.16), transparent 22%, transparent 80%, rgba(0, 0, 0, 0.06)),
      repeating-linear-gradient(90deg, rgba(255, 255, 255, 0.05) 0 1px, transparent 1px 4px),
      rgba(226, 212, 180, 0.62);
    clip-path: polygon(0 0, 100% 0, 98.6% 16%, 100% 34%, 98.8% 52%, 100% 70%, 98.4% 86%, 99.6% 100%, 0.6% 100%, 1.6% 84%, 0 66%, 1.2% 48%, 0 30%, 1.4% 14%);
  }
  .tape.tint {
    background:
      linear-gradient(90deg, rgba(255, 255, 255, 0.18), transparent 22%, transparent 80%, rgba(0, 0, 0, 0.08)),
      repeating-linear-gradient(90deg, rgba(255, 255, 255, 0.06) 0 1px, transparent 1px 4px),
      rgba(var(--accent-rgb), 0.34);
  }
  /* The note: a slip of the same paper, tucked under the ticket's edge. */
  .slip {
    position: relative;
    display: -webkit-box;
    -webkit-line-clamp: 4;
    line-clamp: 4;
    -webkit-box-orient: vertical;
    overflow: hidden;
    width: fit-content;
    max-width: 80%;
    margin: calc(var(--y) + 2px) 0 0 var(--slip-x);
    padding: 14px 16px 0;
    border-bottom: 12px solid #efe3c8;
    rotate: var(--slip);
    background: #efe3c8;
    color: #33261f;
    font-size: 21px;
    line-height: 1.12;
    overflow-wrap: anywhere;
    box-shadow: 0 5px 12px rgba(0, 0, 0, 0.3);
  }
  :global(html[data-light='1']) .slip {
    background: rgb(var(--panel-hi-rgb));
    border-color: rgb(var(--panel-hi-rgb));
    color: var(--text);
  }
  /* A word in the ticket's empty corner, by hand. */
  .scribble {
    position: absolute;
    right: 5%;
    bottom: 23%;
    rotate: var(--say);
    color: color-mix(in srgb, var(--accent) 78%, black);
    font-size: 23px;
    line-height: 1;
    white-space: nowrap;
  }
</style>
