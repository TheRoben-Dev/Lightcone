<script lang="ts">
  // Ask for a title without leaving the Ballot Box: type it, and request it, or vote when someone already has.
  import type { DiscoverSearch, Item } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { openItem, requestTitle } from '../lib/actions';
  import { appear, flow, fold } from '../lib/motion';
  import { requests } from '../lib/requests.svelte';
  import { app } from '../lib/store.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import VoteButton from './VoteButton.svelte';

  // Kept in the address, so coming back from a title finds the same results.
  let q = $state(app.here.query.get('q') ?? '');
  let found = $state.raw<Item[] | null>(null);
  let trouble = $state('');
  let asking = $state('');
  let run = 0;
  let input = $state<HTMLInputElement>();
  const words = $derived(q.trim());

  $effect(() => {
    const w = words;
    void app.dirty;
    const n = ++run;
    const url = w ? `/ballot?q=${encodeURIComponent(w)}` : '/ballot';
    if (location.pathname === '/ballot' && location.pathname + location.search !== url) history.replaceState(history.state, '', url);
    if (w.length < 2) return void (found = null, trouble = '');
    const path = paths.discoverSearch(w);
    const show = (d: DiscoverSearch) => { found = d.items.filter((i) => i.kind === 'movie' || i.kind === 'show').slice(0, 8); trouble = ''; };
    const had = peek<DiscoverSearch>(path);
    if (had) show(had);
    const timer = setTimeout(() => {
      fresh<DiscoverSearch>(path).then((r) => { if (n === run && r) show(r.data); }).catch((e) => { if (n === run && !had) { found = null; trouble = (e as Error).message; } });
    }, had ? 0 : 220);
    return () => clearTimeout(timer);
  });
  const open = (i: Item) => requests.open.find((r) => 'tmdb:' + r.id === i.id);
  async function ask(i: Item) {
    asking = i.id;
    if (await requestTitle(i.id, i.title)) await requests.load();
    asking = '';
  }
</script>

<div class="finder panel" class:full={!!found}>
  <label class="find">
    <Icon name="search" size={20} />
    <input bind:this={input} class="input" type="search" placeholder="What’s missing? Type a title" aria-label="Find a title to request" enterkeyhint="search" autocomplete="off" autocapitalize="off" spellcheck="false" bind:value={q} />
  </label>
  {#if q}<button in:appear class="clear" onclick={() => { q = ''; input?.focus(); }} aria-label="Clear"><Icon name="x" size={18} /></button>{/if}
  {#if words.length > 1}
    {#if trouble}<p in:appear class="dim">{trouble}</p>
    {:else if !found}<p in:appear class="dim">Searching…</p>
    {:else if !found.length}<p in:appear class="dim">Nothing by that name. Try the original title.</p>
    {:else}
      <ul transition:fold use:flow>
        {#each found as i (i.id)}
          {@const r = open(i)}
          <li>
            <button class="title" onclick={() => openItem(i)}>
              <span class="pic">{#if i.poster}<Cover src={i.poster} />{/if}</span>
              <span class="txt"><span class="t" translate="no">{i.title}</span><span class="dim s">{#if i.year}<span translate="no">{i.year}</span>{/if}<span>{i.kind === 'movie' ? 'Movie' : 'TV show'}</span></span></span>
            </button>
            {#if i.source !== 'tmdb'}<span in:appear class="have dim"><Icon name="check" size={16} /><span>In Lightcone</span></span>
            {:else if r}<span in:appear><VoteButton {r} small /></span>
            {:else}<button in:appear class="btn primary ask" disabled={asking === i.id} onclick={() => ask(i)}><Icon name="plus" size={16} stroke={2.6} />Request</button>{/if}
          </li>
        {/each}
      </ul>
    {/if}
  {/if}
</div>

<style>
  .finder { position: relative; padding: 6px; border-radius: var(--radius-lg); }
  .find { position: relative; display: block; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 14px; top: 50%; translate: 0 -50%; z-index: 11; pointer-events: none; }
  .input { min-height: 50px; padding-left: 46px; padding-right: 46px; color: var(--text); background: none; border-color: transparent; font-size: 16px; }
  .input::-webkit-search-cancel-button { display: none; }
  .clear { position: absolute; z-index: 11; top: 11px; right: 10px; display: grid; place-items: center; width: 40px; height: 40px; color: var(--dim); }
  ul { list-style: none; margin: 4px 0 0; padding: 4px 0 0; border-top: 1px solid var(--line); }
  li { display: flex; align-items: center; gap: 10px; padding-right: 8px; border-radius: var(--radius); }
  @media (hover: hover) { li:hover { background: rgba(var(--text-rgb), 0.05); } }
  .title { flex: 1; min-width: 0; display: flex; align-items: center; gap: 14px; padding: 7px 8px; border-radius: var(--radius); text-align: left; }
  .pic { flex: none; width: 40px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .pic :global(img) { display: block; width: 100%; height: 100%; object-fit: cover; }
  .txt { min-width: 0; display: grid; gap: 2px; }
  .t { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 15.5px; font-weight: 600; }
  .s { font-size: 13px; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  .ask { flex: none; min-height: 38px; padding: 0 14px; font-size: 14px; }
  .have { flex: none; display: inline-flex; align-items: center; gap: 6px; font-size: 13.5px; }
  p { margin: 6px 12px 12px; font-size: 14.5px; }
</style>
