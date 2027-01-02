<script lang="ts">
  // Picking a movie or show: to review, or for the favourites on your page. Opens with what you saw last.
  import { api, type Item, type Ticket } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { app } from '../lib/store.svelte';
  import { appear, flow } from '../lib/motion';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  type Pick = { id: string; title: string; year?: number | null; poster?: string | null; kind: 'movie' | 'show'; item?: Item; ticket?: Ticket };
  let { open, title, onpick, onclose }: { open: boolean; title: string; onpick: (p: Pick) => void; onclose: () => void } = $props();

  let q = $state('');
  let found = $state.raw<Pick[] | null>(null);
  let tickets = $state.raw<Ticket[]>([]);
  const recent = $derived.by(() => {
    const seen = new Set<string>();
    return tickets.filter((t) => t.when && !seen.has(t.itemId) && seen.add(t.itemId)).slice(0, 12).map((t): Pick => ({ id: t.itemId, title: t.title, year: t.year, poster: t.poster, kind: 'movie', ticket: t }));
  });
  const rows = $derived(found ?? recent);
  $effect(() => {
    if (!open) return;
    q = '';
    found = null;
    tickets = peek<Ticket[]>(paths.tickets) ?? [];
    fresh<Ticket[]>(paths.tickets).then((r) => { if (r) tickets = r.data; }).catch(() => {});
  });
  let timer = 0;
  function typed() {
    clearTimeout(timer);
    const words = q.trim();
    if (words.length < 2) return void (found = null);
    timer = window.setTimeout(async () => {
      try {
        const got = await api.search(words);
        if (words === q.trim()) found = got.filter((i) => (i.kind === 'movie' || i.kind === 'show') && !i.notInLibrary).slice(0, 30).map((i) => ({ id: i.id, title: i.title, year: i.year, poster: i.poster, kind: i.kind as 'movie' | 'show', item: i }));
      } catch (e) {
        app.notify((e as Error).message, 'error');
      }
    }, 180);
  }
</script>

<Sheet {open} {onclose} {title} wide>
  <div class="box">
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search movies and shows" aria-label="Search movies and shows" autocomplete="off" spellcheck="false" bind:value={q} oninput={typed} /></label>
    {#if !found && recent.length}<h4 class="dim">Seen lately</h4>{/if}
    <div class="rows" use:flow>
      {#each rows as r (r.id)}
        <button class="row" onclick={() => onpick(r)}>
          <span class="pic">{#if r.poster}<Cover src={r.poster} />{/if}</span>
          <span class="txt"><span class="t" translate="no">{r.title}</span><span class="dim s">{#if r.year}<span translate="no">{r.year}</span>{/if}<span>{r.kind === 'movie' ? 'Movie' : 'Show'}</span></span></span>
          <Icon name="forward" size={16} />
        </button>
      {/each}
    </div>
    {#if found && !found.length}<p in:appear class="dim">Nothing in the library by that name.</p>{:else if !rows.length}<p class="dim">Search for a movie or show in the library.</p>{/if}
  </div>
</Sheet>

<style>
  .box { min-height: min(56vh, 480px); }
  .find { position: relative; display: block; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 13px; top: 15px; }
  .find .input { padding-left: 40px; color: var(--text); background: var(--panel-hi); }
  h4 { margin: 16px 4px 4px; font-size: 13px; font-weight: 600; }
  .rows { margin-top: 6px; }
  .row { display: flex; align-items: center; gap: 14px; width: 100%; padding: 7px 6px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.06); } }
  .pic { flex: none; width: 44px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .t { font-weight: 600; font-size: 15.5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { font-size: 13px; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  p { margin: 18px 6px; }
</style>
