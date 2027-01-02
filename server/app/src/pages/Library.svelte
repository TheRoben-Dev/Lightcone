<script lang="ts" module>
  /** How many titles of each kind were drawn when it was left. */
  const drawn = new Map<string, number>();
</script>

<script lang="ts">
  // Movies, Shows or Music: a poster grid with sort and filter, and collection shelves above it.
  import { sideways } from '../lib/sideways';
  import { locale } from '../lib/i18n.svelte';
  import { type Item, type Row as RowT } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import Row from '../components/Row.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import { fresh, libraryView, paths, peek } from '../lib/cache';
  import { whenNear } from '../lib/more';

  let { kind }: { kind: 'movie' | 'show' | 'album' } = $props();
  const allOf = { movie: 'All movies', show: 'All shows', album: 'All albums' };
  const titles = { movie: 'Movies', show: 'Shows', album: 'Music' };
  const sortLabels: Record<string, string> = { Title: 'Title', Added: 'Recently added', Year: 'Year', Rating: 'Rating', Duration: 'Length', LastWatched: 'Last watched', Released: 'Release date' };
  const filterLabels: Record<string, string> = { All: 'All', Unwatched: 'Unwatched', Watched: 'Watched', InProgress: 'In progress', Watchlist: 'Watchlist' };

  // The parent makes a new one of these for each kind.
  // svelte-ignore state_referenced_locally
  const start = libraryView(kind);
  let sort = $state(start.sort);
  let desc = $state(start.desc);
  let filter = $state(start.filter);
  type Answer = { items: Item[]; shelves: RowT[]; sorts: string[]; filters: string[] };
  // Whole libraries: raw, so Svelte doesn't wrap thousands of titles.
  // svelte-ignore state_referenced_locally
  let answer = $state.raw<Answer | null>(peek<Answer>(paths.library(kind, start)) ?? null);
  const items = $derived(answer?.items ?? null);
  const shelves = $derived(answer?.shelves ?? []);
  const sorts = $derived(answer?.sorts ?? []);
  const filters = $derived(answer?.filters ?? []);
  let sheet = $state(false);

  // Only what's near the screen is drawn; coming back to a spot further down draws that far at once.
  const PART = 48;
  // svelte-ignore state_referenced_locally
  let limit = $state(app.returning > 0 ? Math.max(PART, drawn.get(kind) ?? 0) : PART);
  $effect(() => {
    drawn.set(kind, limit);
  });

  let run = 0;
  $effect(() => {
    void app.dirty;
    const view = { sort, desc, filter };
    try { localStorage.setItem(`lc.lib.${kind}`, JSON.stringify(view)); } catch {}
    const n = ++run;
    const path = paths.library(kind, view);
    const have = peek<Answer>(path);
    if (have) answer = have;
    fresh<Answer>(path).then((r) => {
      if (r && n === run) answer = r.data;
    }).catch((e) => n === run && app.notify(e.message, 'error'));
  });

  function pickSort(s: string) {
    if (s === sort) desc = !desc;
    else {
      sort = s;
      desc = s === 'Added' || s === 'Year' || s === 'Rating' || s === 'LastWatched';
    }
    limit = PART;
  }
</script>

<PageHeader title={titles[kind]} />

{#if filter === 'All' && sort === 'Title'}
  {#each shelves as r (r.id)}
    <Row title={r.title} items={r.items} />
  {/each}
{/if}

<!-- Filters in the open, as on any site; the sheet holds the sort orders. -->
<div class="bar">
  <h2 class="label">{shelves.length && filter === 'All' && sort === 'Title' ? allOf[kind] : filterLabels[filter] ?? filter}{#if items?.length}<span transition:fold class="n">{items.length.toLocaleString(locale())}</span>{/if}</h2>
  <div class="scroll-x filters" use:sideways role="group" aria-label="Show">
    {#each filters as f (f)}
      <button class="chip" class:on={filter === f} aria-pressed={filter === f} onclick={() => { filter = f; limit = PART; }}>{filterLabels[f] ?? f}</button>
    {/each}
  </div>
  <button class="chip sort" onclick={() => (sheet = true)} aria-label="Sort by"><Icon name="sort" size={17} /><span>{sortLabels[sort] ?? sort}</span><span class="dir">{desc ? '↓' : '↑'}</span></button>
</div>

{#if items === null}
  <div in:appear class="grid">{#each Array(12) as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{:else if items.length === 0}
  <p in:appear class="dim empty">Nothing here{filter !== 'All' ? ' with this filter' : ''}.</p>
{:else}
  <div in:appear class="grid" class:big={app.size === 'regular'} use:flow>
    {#each items.slice(0, limit) as item (item.id)}
      <Poster {item} />
    {/each}
  </div>
  {#if items.length > limit}<div use:whenNear={() => (limit += PART)}></div>{/if}
{/if}

<Sheet open={sheet} onclose={() => (sheet = false)} title="Sort by">
  <div class="chips">
    {#each sorts as s}
      <button class="chip" class:on={sort === s} onclick={() => pickSort(s)}>
        {sortLabels[s] ?? s}{#if sort === s}<span transition:fold class="dir">{desc ? '↓' : '↑'}</span>{/if}
      </button>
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
  .bar {
    display: grid;
    grid-template-columns: 1fr auto;
    align-items: center;
    gap: 12px;
    padding: 2px 0 16px var(--gutter);
  }
  .bar h2 { margin: 0; font-size: 19px; font-weight: 700; }
  .n { margin-left: 9px; font-size: 14px; font-weight: 500; color: var(--dim); font-variant-numeric: tabular-nums; }
  .filters { grid-column: 1 / -1; display: flex; gap: 8px; padding-right: var(--gutter); }
  .filters .chip, .sort { flex: none; min-height: 38px; padding: 0 14px; font-size: 14px; background: var(--panel); }
  .filters .chip.on { background: var(--text); color: var(--bg); }
  .sort { grid-area: 1 / 2; display: inline-flex; align-items: center; gap: 7px; margin-right: var(--gutter); }
  .sort .dir { margin: 0; color: var(--dim); }
  @media (min-width: 900px) {
    .bar { grid-template-columns: auto 1fr auto; gap: 20px; padding-bottom: 20px; }
    .filters { grid-column: 2; padding: 0; }
    .sort { grid-column: 3; }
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
