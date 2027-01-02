<script lang="ts">
  // A DVD case on the Watchlist's shelf. In the row it shows its spine; pulled out it turns round and
  // shows its front. The first tap pulls it out, the next one opens the title.
  import Cover from './Cover.svelte';
  import type { Item } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { openItem } from '../lib/actions';
  import { tileColor } from '../lib/themes';
  import { longpress } from '../lib/gestures';
  import { menu } from '../lib/menu.svelte';
  import { spine } from '../lib/shelf';

  let { item, out, onpull }: { item: Item; out: boolean; onpull: () => void } = $props();
  // The front is only drawn once it has been pulled out.
  // svelte-ignore state_referenced_locally
  let fronted = $state(out);
  $effect.pre(() => { if (out) fronted = true; });
  let broken = $state(false);
  const progress = $derived(item.position && item.duration ? Math.min(1, item.position / item.duration) : 0);
  // Long names get smaller, down to where they can still be read.
  const size = $derived(Math.max(0.68, Math.min(1, 25 / item.title.length)));
</script>

<button
  class="book"
  class:out
  class:away={item.notInLibrary}
  style="--tile: {tileColor(item.title, app.theme)}; --fit: {size}"
  onclick={() => (out ? openItem(item) : onpull())}
  use:longpress={() => menu.open(item)}
  aria-label={item.title}
  aria-expanded={out}
  title={out ? undefined : item.title}
  data-raw
>
  <span class="spine" aria-hidden="true" translate="no">
    <canvas width="1" height="1" use:spine={item.poster}></canvas>
    <b>{item.title}</b>
    {#if item.year}<i>{item.year}</i>{/if}
  </span>
  <span class="face" aria-hidden="true" translate="no">
    {#if fronted}
      {#if item.poster && !broken}<Cover src={item.poster} onerror={() => (broken = true)} />{:else}<span class="name">{item.title}</span>{/if}
      {#if progress > 0.01}<span class="progress"><span style="width: {progress * 100}%"></span></span>{/if}
    {/if}
  </span>
</button>

<style>
  .book {
    position: relative;
    flex: none;
    width: var(--sw);
    height: var(--h);
    perspective: 900px;
    transition: width 0.46s var(--ease), margin 0.46s var(--ease), transform 0.24s var(--ease);
    scroll-snap-align: none;
  }
  .out { width: var(--w); margin-right: 9px; }
  .out:last-child { margin-right: 0; }
  .spine, .face {
    position: absolute;
    top: 0;
    left: 0;
    height: 100%;
    overflow: hidden;
    backface-visibility: hidden;
    transition: transform 0.46s var(--ease), opacity 0.2s;
  }
  .spine {
    width: var(--sw);
    border-radius: 2px;
    background: var(--tile);
    box-shadow: 0 0 0 0.5px #000, 0 8px 16px rgba(0, 0, 0, 0.5);
    transform-origin: 100% 50%;
  }
  .out .spine { transform: rotateY(-90deg); opacity: 0; }
  .spine canvas { position: absolute; inset: 0; width: 100%; height: 100%; }
  /* Dark enough for white letters on any poster, and the edges of the plastic. */
  .spine::after {
    content: '';
    position: absolute;
    inset: 0;
    background:
      linear-gradient(90deg, rgba(255, 255, 255, 0.24), rgba(255, 255, 255, 0.04) 14%, transparent 40%, rgba(0, 0, 0, 0.4)),
      rgba(10, 8, 10, 0.42);
    box-shadow: inset 0 0 0 2px #131418, inset 0 0 0 2.5px rgba(255, 255, 255, 0.14);
  }
  b {
    position: absolute;
    z-index: 1;
    top: 13px;
    left: 0;
    width: 100%;
    max-height: calc(100% - 46px);
    writing-mode: vertical-rl;
    font: 400 calc(var(--sw) * 0.58 * var(--fit)) / var(--sw) var(--spine);
    letter-spacing: 0.045em;
    text-transform: uppercase;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    color: #fff;
    text-shadow: 0 1px 3px rgba(0, 0, 0, 0.7);
  }
  i {
    position: absolute;
    z-index: 1;
    left: 0;
    right: 0;
    bottom: 10px;
    text-align: center;
    font: 600 10.5px/1 var(--font);
    color: rgba(255, 255, 255, 0.85);
  }
  .face {
    width: var(--w);
    border-radius: 2px 5px 5px 2px;
    background: linear-gradient(100deg, #2c2e34, #111216 30%, #1b1c21);
    box-shadow: 0 0 0 0.5px #000, 0 8px 18px rgba(0, 0, 0, 0.55);
    transform-origin: 0 50%;
    transform: rotateY(88deg);
    opacity: 0;
  }
  .out .face { transform: none; opacity: 1; }
  .face :global(.cover > img), .name {
    position: absolute;
    left: 5%;
    top: 2.4%;
    width: 92%;
    height: 95.2%;
    object-fit: cover;
    border-radius: 1px;
  }
  .name {
    display: flex;
    align-items: flex-end;
    padding: 12px;
    background: linear-gradient(160deg, color-mix(in srgb, var(--tile) 75%, white), var(--tile) 55%);
    color: #fff;
    font-size: 15px;
    font-weight: 700;
    line-height: 1.15;
    text-align: left;
    overflow-wrap: anywhere;
  }
  /* Clear plastic: the hinge's groove, a soft gloss and a lit rim (as in CaseBundle). */
  .face::after {
    content: '';
    position: absolute;
    inset: 0;
    border-radius: inherit;
    background:
      linear-gradient(90deg, transparent 3%, rgba(0, 0, 0, 0.55) 4.4%, rgba(255, 255, 255, 0.25) 5.4%, transparent 8%),
      linear-gradient(112deg, rgba(255, 255, 255, 0.2), rgba(255, 255, 255, 0.04) 32%, transparent 32.4%);
    box-shadow: inset 0 0 0 0.5px rgba(255, 255, 255, 0.28);
  }
  .progress { position: absolute; z-index: 1; left: 12%; right: 9%; bottom: 7%; height: 4px; border-radius: 2px; background: rgba(255, 255, 255, 0.3); overflow: hidden; }
  .progress span { display: block; height: 100%; background: var(--accent); }
  .away canvas, .away .face :global(img) { filter: grayscale(0.85) brightness(0.6); }
  @media (hover: hover) {
    .book:not(.out):hover { transform: translateY(-9px); }
  }
  :global(html.tv) .book:global(.pad-focus):not(.out) { transform: translateY(-9px); }
  :global(html.reduce-motion) .book, :global(html.reduce-motion) .spine, :global(html.reduce-motion) .face { transition: none; }
  @media (prefers-reduced-motion: reduce) { .book, .spine, .face { transition: none; } }
</style>
