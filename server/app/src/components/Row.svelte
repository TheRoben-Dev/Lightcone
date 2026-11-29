<script lang="ts">
  // A titled horizontal shelf with momentum scrolling, snap and soft edge fades.
  import type { Item } from '../lib/api';
  import Poster from './Poster.svelte';
  import { app } from '../lib/store.svelte';

  let { title, items, wide = false, onmore }: { title: string; items: Item[]; wide?: boolean; onmore?: () => void } = $props();

  const width = $derived.by(() => {
    const s = app.size;
    if (wide) return s === 'compact' ? 260 : s === 'medium' ? 280 : 320;
    return s === 'compact' ? 118 : s === 'medium' ? 132 : 158;
  });
  let scroller: HTMLDivElement;
  let atStart = $state(true);
  let atEnd = $state(false);
  function onscroll() {
    atStart = scroller.scrollLeft < 8;
    atEnd = scroller.scrollLeft + scroller.clientWidth > scroller.scrollWidth - 8;
  }
</script>

{#if items.length}
  <section class="shelf">
    <header>
      <h2 class="label">{title}</h2>
      {#if onmore}<button class="more label" onclick={onmore}>See all</button>{/if}
    </header>
    <div class="fade" class:start={atStart} class:end={atEnd}>
      <div class="scroll-x track" bind:this={scroller} {onscroll} style="--w: {width}px">
        {#each items as item, i (item.id)}
          <div class="cell"><Poster {item} {wide} delay={Math.min(i, 8) * 35} /></div>
        {/each}
      </div>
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
  .fade {
    --l: 0px;
    --r: 28px;
    mask-image: linear-gradient(to right, transparent 0, #000 var(--l), #000 calc(100% - var(--r)), transparent 100%);
    -webkit-mask-image: linear-gradient(to right, transparent 0, #000 var(--l), #000 calc(100% - var(--r)), transparent 100%);
  }
  .fade:not(.start) { --l: 28px; }
  .fade.end { --r: 0px; }
  .track {
    display: flex;
    gap: 12px;
    padding: 2px var(--gutter) 6px;
    scroll-snap-type: x proximity;
    scroll-padding: 0 var(--gutter);
  }
  .cell {
    flex: 0 0 var(--w);
    width: var(--w);
    scroll-snap-align: start;
  }
</style>
