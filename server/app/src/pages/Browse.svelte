<script lang="ts">
  import { flow, fold } from '../lib/motion';
  // One list or genre from the movie database, as a grid that grows.
  import type { DiscoverPage, Item } from '../lib/api';
  import { fresh, paths, peekParts } from '../lib/cache';
  import Poster from '../components/Poster.svelte';
  import Icon from '../components/Icon.svelte';
  import { app } from '../lib/store.svelte';

  let { id }: { id: string } = $props();
  let kind = $state(app.route.query.get('kind') === 'tv' ? 'tv' : 'movie');
  // Every part loaded so far. Coming back starts with all of them, so the page is as long as it was.
  let parts = $state.raw<DiscoverPage[]>([]);
  const list = $derived(parts.at(-1) ?? null);
  const items = $derived([...new Map(parts.flatMap((p) => p.items).map((i): [string, Item] => [i.id, i])).values()]);
  let busy = $state(false);
  let error = $state('');
  let run = 0;

  async function load(page: number, before = parts) {
    const n = ++run;
    busy = true;
    try {
      const r = await fresh<DiscoverPage>(paths.discoverList(id, kind, page));
      if (n !== run || !r) return;
      parts = [...before.slice(0, page - 1), r.data, ...before.slice(page)];
      error = '';
    } catch (e) {
      if (n === run) error = (e as Error).message;
    } finally {
      if (n === run) busy = false;
    }
  }
  async function open() {
    const had = peekParts<DiscoverPage>((p) => paths.discoverList(id, kind, p));
    if (had.length) parts = had;
    const mine = kind;
    for (let p = 1, n = Math.max(1, had.length); p <= n && mine === kind && !error; p++) await load(p, p === 1 ? had : parts);
  }
  open();
  function pick(k: string) {
    kind = k;
    history.replaceState(history.state, '', `/browse/${id}?kind=${k}`);
    error = '';
    open();
  }
</script>

<div class="top"><button class="btn round ghost" onclick={() => { app.back('/search'); }} aria-label="Back"><Icon name="back" /></button><h1 class="label">{list?.title ?? ''}</h1></div>
{#if list?.both}
  <div transition:fold class="kinds">
    <button class="chip" class:on={kind === 'movie'} aria-pressed={kind === 'movie'} onclick={() => pick('movie')}>Movies</button>
    <button class="chip" class:on={kind === 'tv'} aria-pressed={kind === 'tv'} onclick={() => pick('tv')}>Shows</button>
  </div>
{/if}
<div class="grid" use:flow>
  {#each items as item, i (item.id)}<Poster {item} />{/each}
</div>
{#if error}<p transition:fold class="dim msg">{error}</p>{/if}
{#if list && list.page < list.pages}
  <div transition:fold class="msg"><button class="btn" disabled={busy} onclick={() => load(list!.page + 1)}>{busy ? 'Loading…' : 'Show more'}</button></div>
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
