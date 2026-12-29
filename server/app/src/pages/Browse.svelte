<script lang="ts">
  // One list or genre from the movie database, as a grid that grows.
  import { api, type DiscoverPage, type Item } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import Icon from '../components/Icon.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';

  let { id }: { id: string } = $props();
  let kind = $state(app.route.query.get('kind') === 'tv' ? 'tv' : 'movie');
  let list = $state<DiscoverPage | null>(null);
  let items = $state<Item[]>([]);
  let busy = $state(false);
  let error = $state('');
  let run = 0;

  async function load(page: number) {
    const n = ++run;
    busy = true;
    try {
      const r = await api.discoverList(id, kind, page);
      if (n !== run) return;
      list = r;
      items = page === 1 ? r.items : [...items, ...r.items.filter((i) => !items.some((m) => m.id === i.id))];
      error = '';
    } catch (e) {
      if (n === run) error = (e as Error).message;
    } finally {
      if (n === run) busy = false;
    }
  }
  load(1);
  function pick(k: string) {
    sound.play('toggle');
    kind = k;
    history.replaceState(history.state, '', `/browse/${id}?kind=${k}`);
    load(1);
  }
</script>

<div class="top"><button class="btn round ghost" onclick={() => { sound.play('back'); app.back('/search'); }} aria-label="Back"><Icon name="back" /></button><h1 class="label">{list?.title ?? ''}</h1></div>
{#if list?.both}
  <div class="kinds">
    <button class="chip" class:on={kind === 'movie'} aria-pressed={kind === 'movie'} onclick={() => pick('movie')}>Movies</button>
    <button class="chip" class:on={kind === 'tv'} aria-pressed={kind === 'tv'} onclick={() => pick('tv')}>Shows</button>
  </div>
{/if}
<div class="grid">
  {#each items as item, i (item.id)}<Poster {item} delay={Math.min(i % 20, 12) * 20} />{/each}
</div>
{#if error}<p class="dim msg">{error}</p>{/if}
{#if list && list.page < list.pages}
  <div class="msg"><button class="btn" disabled={busy} onclick={() => load(list!.page + 1)}>{busy ? 'Loading…' : 'Show more'}</button></div>
{/if}

<style>
  .top { display: flex; align-items: center; gap: 8px; padding: calc(12px + var(--safe-top)) var(--gutter) 14px; min-height: 48px; }
  h1 { margin: 0; font-size: clamp(24px, 4vw, 34px); }
  .kinds { display: flex; gap: 8px; padding: 0 var(--gutter) 18px; }
  .chip { min-height: 40px; padding: 0 18px; border-radius: 999px; background: var(--panel); border: 1px solid var(--line); font-weight: 600; font-size: 14px; }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(110px, 1fr)); gap: 18px 12px; padding: 0 var(--gutter) 30px; }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); }
  }
  .msg { padding: 0 var(--gutter) 24px; }
</style>
