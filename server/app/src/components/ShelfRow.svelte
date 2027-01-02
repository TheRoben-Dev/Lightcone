<script lang="ts">
  // One shelf of the Watchlist: its titles as DVD cases on a plank, one of them pulled out and named below.
  import type { Item, WatchNote } from '../lib/api';
  import { appear, flow } from '../lib/motion';
  import { sideways } from '../lib/sideways';
  import { why, type Shelf } from '../lib/shelf';
  import Avatar from './Avatar.svelte';
  import ShelfBook from './ShelfBook.svelte';

  let { shelf, about, now, trailers, pulled, onpull }: {
    shelf: Shelf; about: Record<string, WatchNote>; now: number; trailers: number;
    /** The case someone pulled out here. Otherwise it's the first. */
    pulled?: string; onpull: (id: string) => void;
  } = $props();
  const out = $derived(shelf.items.find((i) => i.id === pulled) ?? shelf.items[0]);
  const note = $derived(about[out.id]);

  /** A case near the edge has to come into view once it has turned round. */
  function pull(item: Item, e: HTMLElement | null) {
    onpull(item.id);
    setTimeout(() => e?.querySelector('.out')?.scrollIntoView({ behavior: 'smooth', block: 'nearest', inline: 'nearest' }), 470);
  }
  let row = $state<HTMLElement | null>(null);
</script>

<section class="group" class:one={shelf.items.length === 1} aria-label={shelf.name}>
  <div class="hold">
    <div class="scroll-x stand" use:sideways use:flow bind:this={row}>
      {#each shelf.items as item (item.id)}<ShelfBook {item} out={item.id === out.id} onpull={() => pull(item, row)} />{/each}
    </div>
  </div>
  <div class="edge"><h2>{shelf.name}</h2><span class="n">{shelf.items.length}</span></div>
  {#key out.id}
    <div class="cap" in:appear>
      <strong translate="no">{out.title}</strong>
      {#if note?.from}
        <span class="by"><Avatar account={note.from} size={18} /><span>{#if note.note}<span translate="no">{note.from.name}: “{note.note}”</span>{:else}{`Sent by ${note.from.name}`}{/if}</span></span>
      {:else}
        <span class="by">{why(out, note, now, trailers)}</span>
      {/if}
    </div>
  {/key}
</section>

<style>
  .group { min-width: 0; max-width: 100%; flex: 1 1 auto; }
  .hold { position: relative; }
  .stand {
    display: flex;
    align-items: flex-end;
    gap: 3px;
    padding: 14px 34px 0 8px;
  }
  .edge {
    position: relative;
    display: flex;
    align-items: center;
    gap: 8px;
    height: 27px;
    padding: 0 10px;
    background: var(--plank);
    box-shadow: 0 -1px 0 var(--plank-lip), 0 18px 26px -14px rgba(0, 0, 0, 0.9);
  }
  .edge h2, :global(html[data-theme='dossier']) .edge h2 { margin: 0; font-family: inherit; font-size: 13.5px; font-weight: 650; letter-spacing: 0; white-space: nowrap; }
  .n { font-size: 13px; color: color-mix(in srgb, var(--text) 70%, transparent); font-variant-numeric: tabular-nums; }
  .cap {
    display: grid;
    gap: 3px;
    width: 0; /* the words never make a shelf wider */
    min-width: min(100%, calc(var(--w) + 90px));
    padding: 11px 10px 0;
  }
  strong { font-size: 15px; font-weight: 600; line-height: 1.25; }
  .by { display: flex; align-items: flex-start; gap: 7px; font-size: 13.5px; line-height: 1.35; color: var(--dim); min-height: 18px; overflow-wrap: anywhere; }
</style>
