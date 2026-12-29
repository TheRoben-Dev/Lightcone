<script lang="ts">
  // Movies, Shows or Music: a poster grid with sort and filter, and collection shelves above it.
  import { api, type Item, type Row as RowT } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import Row from '../components/Row.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';

  let { kind }: { kind: 'movie' | 'show' | 'album' } = $props();
  const titles = { movie: 'Movies', show: 'Shows', album: 'Music' };
  const sortLabels: Record<string, string> = { Title: 'Title', Added: 'Recently added', Year: 'Year', Rating: 'Rating', Duration: 'Length', LastWatched: 'Last watched', Released: 'Release date' };
  const filterLabels: Record<string, string> = { All: 'All', Unwatched: 'Unwatched', Watched: 'Watched', InProgress: 'In progress', Watchlist: 'Watchlist' };

  const key = $derived(`lc.lib.${kind}`);
  let sort = $state('Title');
  let desc = $state(false);
  let filter = $state('All');
  let items = $state<Item[] | null>(null);
  let shelves = $state<RowT[]>([]);
  let sorts = $state<string[]>([]);
  let filters = $state<string[]>([]);
  let sheet = $state(false);

  $effect(() => {
    try {
      const saved = JSON.parse(localStorage.getItem(key) ?? 'null');
      if (saved) ({ sort, desc, filter } = saved);
    } catch {}
  });

  $effect(() => {
    void app.dirty;
    const k = kind, s = sort, d = desc, f = filter;
    try { localStorage.setItem(`lc.lib.${k}`, JSON.stringify({ sort: s, desc: d, filter: f })); } catch {}
    api.library(k, s, d, f).then((r) => {
      items = r.items;
      shelves = r.shelves;
      sorts = r.sorts;
      filters = r.filters;
    }).catch((e) => app.notify(e.message, 'error'));
  });

  function pickSort(s: string) {
    sound.play('toggle');
    if (s === sort) desc = !desc;
    else {
      sort = s;
      desc = s === 'Added' || s === 'Year' || s === 'Rating' || s === 'LastWatched';
    }
  }
</script>

<PageHeader title={titles[kind]}>
  {#snippet actions()}
    <button class="btn ghost" onclick={() => { sound.play('confirm'); sheet = true; }} aria-label="Sort and filter">
      <Icon name="sort" size={20} />{#if app.size !== 'compact'}<span>{sortLabels[sort] ?? sort}{filter !== 'All' ? ` · ${filterLabels[filter] ?? filter}` : ''}</span>{/if}
    </button>
  {/snippet}
</PageHeader>

{#if filter === 'All' && sort === 'Title'}
  {#each shelves.slice(0, 4) as r (r.id)}
    <Row title={r.title} items={r.items} />
  {/each}
{/if}

{#if items === null}
  <div class="grid">{#each Array(12) as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{:else if items.length === 0}
  <p class="dim empty">Nothing here{filter !== 'All' ? ' with this filter' : ''}.</p>
{:else}
  <div class="grid" class:big={app.size === 'regular'}>
    {#each items as item, i (item.id)}
      <Poster {item} delay={Math.min(i, 18) * 22} />
    {/each}
  </div>
{/if}

<Sheet open={sheet} onclose={() => (sheet = false)} title="Sort and filter">
  <h4 class="label dim">Sort by</h4>
  <div class="chips">
    {#each sorts as s}
      <button class="chip" class:on={sort === s} onclick={() => pickSort(s)}>
        {sortLabels[s] ?? s}{#if sort === s}<span class="dir">{desc ? '↓' : '↑'}</span>{/if}
      </button>
    {/each}
  </div>
  <h4 class="label dim">Show</h4>
  <div class="chips">
    {#each filters as f}
      <button class="chip" class:on={filter === f} onclick={() => { sound.play('toggle'); filter = f; }}>{filterLabels[f] ?? f}</button>
    {/each}
  </div>
</Sheet>

<style>
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(calc(104px * var(--poster, 1)), 1fr));
    gap: 18px 12px;
    padding: 4px var(--gutter) 30px;
  }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(calc(128px * var(--poster, 1)), 1fr)); gap: 22px 16px; }
  }
  .grid.big {
    grid-template-columns: repeat(auto-fill, minmax(calc(150px * var(--poster, 1)), 1fr));
  }
  .ph {
    aspect-ratio: 2/3;
    border-radius: var(--radius);
  }
  .empty {
    padding: 20px var(--gutter);
  }
  h4 {
    margin: 10px 4px 8px;
    font-size: 13px;
    font-weight: 600;
  }
  .chips {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-bottom: 8px;
  }
  .chip {
    min-height: 40px;
    padding: 0 16px;
    border-radius: 999px;
    background: var(--panel-hi);
    border: 1px solid var(--line);
    font-size: 14.5px;
    font-weight: 600;
    transition: background-color 0.2s, color 0.2s, transform 0.15s;
  }
  .chip:active { transform: scale(0.95); }
  .chip.on {
    background: var(--accent);
    color: var(--on-accent);
    border-color: transparent;
  }
  .dir { margin-left: 6px; }
</style>
