<script lang="ts">
  import { api, type Item } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Row from '../components/Row.svelte';
  import { app } from '../lib/store.svelte';

  let items = $state<Item[] | null>(null);
  let off = $state<Item[]>([]);
  let saved = $state<Item[]>([]);
  $effect(() => {
    void app.dirty;
    api.watchlist().then((w) => {
      items = w.items;
      off = w.offServer;
      saved = w.saved;
    });
  });
</script>

<PageHeader title="Watchlist" />
{#if items && items.length === 0 && off.length === 0 && saved.length === 0}
  <div class="empty panel">
    <h2 class="label">Nothing saved yet</h2>
    <p class="dim">Long-press any movie or show and pick “Add to watchlist”. Your Plex watchlist syncs here too.</p>
  </div>
{:else if items}
  <div class="grid">
    {#each items as item, i (item.id)}<Poster {item} delay={Math.min(i, 16) * 22} />{/each}
  </div>
  {#if saved.length}<Row title="Not in Lightcone yet" items={saved} />{/if}
  {#if off.length}<Row title="On your Plex watchlist, not on your server" items={off} />{/if}
{/if}

<style>
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(calc(110px * var(--poster, 1)), 1fr));
    gap: 18px 12px;
    padding: 0 var(--gutter) 30px;
  }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(calc(140px * var(--poster, 1)), 1fr)); }
  }
  .empty {
    margin: 10px var(--gutter);
    padding: 26px;
    text-align: center;
  }
  .empty h2 { margin: 0 0 6px; }
</style>
