<script lang="ts">
  // A titled horizontal shelf: swipe on touch, arrows with a mouse. Only what's near is drawn.
  import { sideways } from '../lib/sideways';
  import { flow } from '../lib/motion';
  import { casesOf } from '../lib/actions';
  import type { Item } from '../lib/api';
  import Icon from './Icon.svelte';
  import Poster from './Poster.svelte';
  import { app } from '../lib/store.svelte';
  import { menu } from '../lib/menu.svelte';
  import { tv } from '../lib/tv';

  let { title, items, wide = false, onmore }: { title: string; items: Item[]; wide?: boolean; onmore?: () => void } = $props();

  const width = $derived.by(() => {
    const s = app.size;
    if (wide) return s === 'compact' ? 260 : s === 'medium' ? 280 : 320;
    return s === 'compact' ? 118 : s === 'medium' ? 132 : 158;
  });
  /** Shelves of categories: cases side by side need more room than one poster. */
  const bundles = $derived(!wide && items.some((i) => casesOf(i)));
  let scroller = $state<HTMLDivElement>(null!);
  let atStart = $state(true);
  let atEnd = $state(true);
  const PART = 14;
  let limit = $state(PART);
  $effect(() => {
    void items;
    void app.width;
    if (scroller) onscroll();
  });
  function page(way: number) {
    limit += PART;
    requestAnimationFrame(() => scroller.scrollBy({ left: way * scroller.clientWidth * 0.85, behavior: 'smooth' }));
  }
  function onscroll() {
    if (scroller.scrollLeft + scroller.clientWidth * 3 > scroller.scrollWidth && limit < items.length) limit += PART;
    atStart = scroller.scrollLeft < 8;
    atEnd = scroller.scrollLeft + scroller.clientWidth > scroller.scrollWidth - 8;
  }
</script>

{#if items.length}
  <section class="shelf" style="--w: {bundles ? Math.round(width * 1.2) : width}px" class:wide class:bundles>
    <header>
      <h2 class="label">{title}</h2>
      {#if onmore}<button class="more label" onclick={onmore}>See all</button>{/if}
    </header>
    <div class="rail">
      <div class="scroll-x track" use:sideways={{ arrows: false }} use:flow bind:this={scroller} {onscroll}>
        {#each items.slice(0, limit) as item (item.id)}
          <div class="cell"><Poster {item} {wide} />{#if wide && item.continuing && !tv.on}<button class="dots" onclick={() => menu.open(item)} aria-label="More" title="More" aria-haspopup="dialog"><Icon name="more" size={20} stroke={3} /></button>{/if}</div>
        {/each}
      </div>
      {#if !atStart}<button class="arrow left" onclick={() => page(-1)} tabindex="-1" aria-hidden="true"><Icon name="back" size={20} /></button>{/if}
      {#if !atEnd}<button class="arrow right" onclick={() => page(1)} tabindex="-1" aria-hidden="true"><Icon name="forward" size={20} /></button>{/if}
    </div>
  </section>
{/if}

<style>
  .shelf {
    margin: 0 0 26px;
  }
  header {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    padding: 0 calc(var(--gutter) + var(--safe-right)) 0 var(--gutter);
    margin-bottom: 10px;
  }
  h2 {
    margin: 0;
    font-size: 19px;
    font-weight: 700;
  }
  .more {
    color: var(--accent-text);
    font-size: 14px;
    font-weight: 600;
    min-height: 32px;
  }
  .rail { position: relative; }
  .arrow { display: none; }
  @media (hover: hover) {
    :global(html:not(.tv)) .arrow {
      position: absolute;
      top: calc(var(--w) * 0.75 - 20px);
      z-index: 3;
      display: grid;
      place-items: center;
      width: 42px;
      height: 42px;
      border-radius: 999px;
      background: var(--panel-hi);
      border: 1px solid var(--line);
      box-shadow: 0 6px 20px rgba(0, 0, 0, 0.5);
      opacity: 0;
      transition: opacity 0.15s, background-color 0.15s;
    }
    :global(html:not(.tv)) .wide .arrow { top: calc(var(--w) * 0.28 - 20px); }
    :global(html:not(.tv)) .bundles .arrow { top: calc(var(--w) * 0.56 - 20px); }
    .left { left: calc(var(--gutter) - 21px); }
    .right { right: calc(var(--gutter) - 21px); }
    .rail:hover .arrow { opacity: 1; }
    .arrow:hover { background: var(--line); }
  }
  .track {
    display: flex;
    gap: 12px;
    margin-top: -12px; /* room for a cover that leans, inside the part that clips */
    padding: 14px var(--gutter) 6px;
    scroll-snap-type: x proximity;
    scroll-padding: 0 var(--gutter);
  }
  .bundles .track { gap: 18px; }
  .cell {
    flex: 0 0 var(--w);
    width: var(--w);
    scroll-snap-align: start;
    position: relative;
  }
  .dots { position: absolute; z-index: 2; top: 4px; right: 4px; width: 44px; height: 44px; display: grid; place-items: center; color: #fff; }
  .dots::before { content: ''; position: absolute; inset: 6px; z-index: -1; border-radius: 50%; background: rgba(0, 0, 0, 0.55); transition: background-color 0.15s; }
  @media (hover: hover) { .dots:hover::before { background: rgba(0, 0, 0, 0.8); } }
</style>
