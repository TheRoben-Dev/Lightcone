<script lang="ts">
  // One search for everything: what's in Lightcone first, then every other movie, show and anime
  // (TMDB). Before typing, rows and genres to browse.
  import { appear, flow, fold } from '../lib/motion';
  import { onDestroy } from 'svelte';
  import { type Discover, type DiscoverSearch, type Item, type Person, type Row as RowData } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import PersonRow from '../components/PersonRow.svelte';
  import Row from '../components/Row.svelte';
  import Icon from '../components/Icon.svelte';
  import { app } from '../lib/store.svelte';
  import { fresh, paths, peek, peekParts } from '../lib/cache';
  import { tv } from '../lib/tv';

  // The side menu has the search field where there's room for one; the page brings its own elsewhere.
  const boxed = $derived(app.size === 'regular' && !tv.on);
  app.search = app.route.query.get('q') ?? '';
  onDestroy(() => (app.search = ''));
  const q = $derived(app.search);
  let mine = $state.raw<Item[]>([]);
  let more = $state.raw<Item[]>([]);
  let people = $state.raw<Person[]>([]);
  let page = $state(1);
  let pages = $state(1);
  let searched = $state(''); // the words the library's results are for
  let looking = $state(false);
  let trouble = $state('');
  let info = $state.raw<Discover | null>(peek<Discover>('/api/discover') ?? null);
  let rows = $state.raw<RowData[] | null>(peek<RowData[]>('/api/discover/home') ?? null);
  let timer = 0;
  let run = 0;
  let input = $state<HTMLInputElement>();

  $effect(() => {
    void app.dirty;
    fresh<Discover>('/api/discover').then((r) => {
      if (!r) return;
      const d = r.data;
      info = d;
      // With nothing to browse the keyboard may as well be up; otherwise leave the rows in view.
      if (!tv.on && (!d.ready || matchMedia('(pointer: fine)').matches)) input?.focus({ preventScroll: true });
      if (d.ready) fresh<RowData[]>('/api/discover/home').then((r) => { if (r) rows = r.data; trouble = ''; }).catch((e) => { rows ??= []; trouble = e.message; });
    }).catch(() => {});
  });

  $effect(() => {
    const query = q.trim();
    void app.dirty;
    const ready = !!info?.ready;
    clearTimeout(timer);
    // Kept in the address, so coming back from a title finds the same results.
    const url = query ? `/search?q=${encodeURIComponent(query)}` : '/search';
    if (location.pathname === '/search' && location.pathname + location.search !== url) history.replaceState(history.state, '', url);
    const n = ++run;
    if (!query) {
      mine = more = [];
      people = [];
      searched = '';
      looking = false;
      return;
    }
    // Asked before, say when coming back from a title: those results are up at once.
    const had = peek<Item[]>(paths.search(query));
    const parts = peekParts<DiscoverSearch>((p) => paths.discoverSearch(query, p));
    if (had) {
      mine = had;
      searched = query;
    }
    if (parts.length) take(parts);
    looking = ready && !parts.length;
    timer = window.setTimeout(async () => {
      fresh<Item[]>(paths.search(query)).then((r) => {
        if (n !== run || !r) return;
        mine = r.data;
        searched = query;
      }).catch((e) => { if (n === run) trouble = e.message; });
      if (!ready) return;
      try {
        const r = await fresh<DiscoverSearch>(paths.discoverSearch(query));
        if (n !== run || !r) return;
        take([r.data, ...parts.slice(1)]);
        trouble = '';
      } catch (e) {
        if (n !== run || parts.length) return;
        more = [];
        people = [];
        trouble = (e as Error).message;
      } finally {
        if (n === run) looking = false;
      }
    }, had ? 0 : 220);
  });
  function take(parts: DiscoverSearch[]) {
    more = [...new Map(parts.flatMap((p) => p.items).map((i): [string, Item] => [i.id, i])).values()];
    people = parts[0].people;
    page = parts.at(-1)!.page;
    pages = parts.at(-1)!.pages;
  }

  // Titles TMDB matched by another name (a Japanese title, say) that the library has join the first group.
  const owned = $derived([...mine, ...more.filter((i) => i.source !== 'tmdb' && !mine.some((m) => m.id === i.id))]);
  const others = $derived(more.filter((i) => i.source === 'tmdb'));

  async function next() {
    const n = run;
    looking = true;
    try {
      const r = await fresh<DiscoverSearch>(paths.discoverSearch(q.trim(), page + 1));
      if (n !== run || !r) return;
      more = [...more, ...r.data.items.filter((i) => !more.some((m) => m.id === i.id))];
      page = r.data.page;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      if (n === run) looking = false;
    }
  }
  function browse(id: string) {
    app.navigate('/browse/' + id);
  }
</script>

<PageHeader title="Search">
  {#snippet actions()}
    {#if info?.ready && !boxed}
      <button transition:fold class="btn ghost" class:round={app.size === 'compact' && !info.openRequests} aria-haspopup="dialog" onclick={() => (app.requests = true)} aria-label="Requests">
        <Icon name="bell" size={20} />{#if app.size !== 'compact'}<span transition:fold>Requests</span>{/if}{#if info.openRequests}<span transition:fold class="count">{info.openRequests}</span>{/if}
      </button>
    {/if}
  {/snippet}
</PageHeader>
{#if !boxed}
<div transition:fold class="box">
  <span class="icon"><Icon name="search" size={20} /></span>
  <input bind:this={input} class="input" data-search type="search" placeholder={info?.ready ? (app.size === 'compact' ? 'Any movie, show or anime' : 'Any movie, show, anime or person') : 'Movies, shows, people…'} aria-label="Search" bind:value={app.search} enterkeyhint="search" autocomplete="off" autocapitalize="off" spellcheck="false" />
  {#if q}<button transition:fold class="clear" onclick={() => (app.search = '')} aria-label="Clear"><Icon name="x" size={18} /></button>{/if}
</div>
{/if}

{#if q.trim()}
  {#if owned.length}
    {#if info?.ready}<h2 transition:fold class="label">In Lightcone</h2>{/if}
    <div transition:fold class="grid" use:flow>
      {#each owned as item, i (item.id)}<Poster {item} />{/each}
    </div>
  {/if}
  {#if others.length}
    <h2 transition:fold class="label">Everything else</h2>
    <div transition:fold class="grid" use:flow>
      {#each others as item, i (item.id)}<Poster {item} />{/each}
    </div>
  {/if}
  {#if people.length}<PersonRow title="People" {people} />{/if}
  {#if trouble}
    <p in:appear class="dim msg">{trouble}</p>
  {:else if looking && !others.length}
    <p in:appear class="dim msg">Searching…</p>
  {:else if !looking && searched === q.trim() && !owned.length && !others.length && !people.length}
    <p in:appear class="dim msg">Nothing matches “{q.trim()}”.</p>
  {/if}
  {#if others.length && page < pages}
    <div transition:fold class="msg"><button class="btn" disabled={looking} onclick={next}>{looking ? 'Loading…' : 'Show more'}</button></div>
  {/if}
{:else if info?.ready}
  <div in:appear class="scroll-x genres">
    <button class="chip" onclick={() => browse('anime')}>Anime</button>
    {#each info.genres as g (g.id)}<button class="chip" onclick={() => browse(g.id)}>{g.name}</button>{/each}
  </div>
  {#if trouble}<p transition:fold class="dim msg">{trouble}</p>{/if}
  {#each rows ?? [] as r (r.id)}<Row title={r.title} items={r.items} onmore={() => browse(r.id)} />{/each}
  {#if !rows}
    <div transition:fold class="wait">{#each { length: 8 } as _}<div class="skeleton"></div>{/each}</div>
  {/if}
{:else if info && app.isAdmin}
  <div in:appear class="empty panel">
    <h2 class="label">Search any movie, show or anime</h2>
    <p class="dim">Search only covers this library for now. Connect the free movie database and it finds everything, with Play on what you have and a Request button for the rest.</p>
    <button class="btn primary" onclick={() => app.navigate('/settings/server')}>Connect it</button>
  </div>
{/if}

<style>
  .count {
    min-width: 20px;
    padding: 1px 6px;
    border-radius: 10px;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 12px;
    font-weight: 700;
    text-align: center;
  }
  .box {
    position: relative;
    margin: 0 var(--gutter) 18px;
    max-width: 640px;
  }
  .icon {
    position: absolute;
    left: 14px;
    top: 50%;
    translate: 0 -50%;
    z-index: 11; /* over the field, also while a remote's focus ring lifts it */
    pointer-events: none;
    color: var(--dim);
    display: flex;
  }
  .input {
    padding-left: 44px;
    padding-right: 44px;
    border-radius: 999px;
    min-height: 50px;
  }
  .input::-webkit-search-cancel-button { display: none; }
  .clear {
    position: absolute;
    z-index: 11;
    right: 8px;
    top: 50%;
    translate: 0 -50%;
    width: 36px;
    height: 36px;
    display: grid;
    place-items: center;
    color: var(--dim);
  }
  h2 { margin: 4px var(--gutter) 12px; font-size: 19px; }
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(110px, 1fr));
    gap: 18px 12px;
    padding: 0 var(--gutter) 30px;
  }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); }
  }
  .genres { display: flex; flex: none; gap: 8px; padding: 2px var(--gutter) 20px; }
  :global(html.pad-on) .genres { padding-block: 12px; margin-bottom: 8px; }
  .chip {
    flex: none;
    min-height: 40px;
    padding: 0 16px;
    border-radius: 999px;
    background: var(--panel);
    border: 1px solid var(--line);
    font-weight: 600;
    font-size: 14px;
  }
  .chip:active { background: var(--panel-hi); }
  .wait { display: flex; gap: 12px; padding: 0 var(--gutter); overflow: hidden; }
  .wait .skeleton { flex: 0 0 132px; aspect-ratio: 2/3; border-radius: var(--radius); }
  .msg { padding: 0 var(--gutter) 24px; }
  .empty { margin: 10px var(--gutter); padding: 26px; max-width: 640px; }
  .empty h2 { margin: 0 0 6px; }
  .empty p { margin: 0 0 16px; line-height: 1.5; }
</style>
