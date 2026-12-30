<script lang="ts">
  import { appear, flow } from '../lib/motion';
  import { type Item } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Row from '../components/Row.svelte';
  import { app } from '../lib/store.svelte';
  import { fresh, paths, peek } from '../lib/cache';

  type Lists = { items: Item[]; offServer: Item[]; saved: Item[] };
  let lists = $state.raw<Lists | null>(peek<Lists>(paths.watchlist) ?? null);
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<Lists>(paths.watchlist).then((r) => {
      if (r) lists = r.data;
      error = '';
    }).catch((e) => (error = e.message));
  });
  const items = $derived(lists?.items ?? null);
  const off = $derived(lists?.offServer ?? []);
  const saved = $derived(lists?.saved ?? []);
</script>

<PageHeader title="Watchlist" />
{#if items && items.length === 0 && off.length === 0 && saved.length === 0}
  <div in:appear class="empty panel">
    <h2 class="label">Nothing saved yet</h2>
    <p class="dim">Long-press any movie or show and pick “Add to watchlist”. Your Plex watchlist syncs here too.</p>
  </div>
{:else if items}
  <div in:appear class="grid" use:flow>
    {#each items as item (item.id)}<Poster {item} />{/each}
  </div>
  {#if saved.length}<Row title="Not in Lightcone yet" items={saved} />{/if}
  {#if off.length}<Row title="On your Plex watchlist, not on your server" items={off} />{/if}
{:else if error}
  <p in:appear class="dim msg">{error}</p>
{:else}
  <div in:appear class="grid">{#each { length: 12 } as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{/if}

<style>
  .ph { aspect-ratio: 2/3; border-radius: var(--radius); }
  .msg { padding: 0 var(--gutter); }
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
