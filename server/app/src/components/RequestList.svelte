<script lang="ts">
  // Titles people asked for, for the owner and admins to answer.
  import { locale } from '../lib/i18n.svelte';
  import { api, type MediaRequest } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { slide } from 'svelte/transition';
  import { fold, still } from '../lib/motion';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { seasonList } from '../lib/actions';

  let { total = $bindable(0) }: { total?: number } = $props();
  let answered = $state(false);
  let all = $state.raw<MediaRequest[] | null>(peek<MediaRequest[]>(paths.requests) ?? null);
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<MediaRequest[]>(paths.requests).then((r) => { if (r) all = r.data; error = ''; }).catch((e) => (error = e.message));
  });
  const open = $derived(all?.filter((r) => r.status === 'open') ?? []);
  const closed = $derived(all?.filter((r) => r.status !== 'open') ?? []);
  $effect(() => { total = all?.length ?? 0; });
  const day = (d: string) => new Date(d).toLocaleDateString(locale(), { dateStyle: 'medium' });

  async function close(r: MediaRequest, status: 'declined' | 'available' | 'removed') {
    try {
      await api.closeRequest(r.id, status);
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

{#snippet row(r: MediaRequest)}
  <li class="req" out:slide={{ duration: still() ? 0 : 220 }}>
    <button class="open" onclick={() => { app.notices = false; app.navigate(itemPath(r.itemId)); }}>
      <span class="art">{#if r.poster}<Cover src={r.poster} />{/if}</span>
      <span class="text">
        <span class="name" translate="no">{r.title}{#if r.year}<span transition:fold class="dim">{' '}({r.year})</span>{/if}</span>
        {#if r.seasons.length}<span transition:fold class="small">{seasonList(r.seasons).replace('s', 'S')}</span>{/if}
        <span class="dim small">{r.people.length ? `${r.people.join(', ')} · ` : ''}{day(r.asked)}{r.status === 'available' ? ' · In Lightcone' : r.status === 'declined' ? ' · Declined' : ''}</span>
      </span>
    </button>
    <span class="acts">
      {#if r.status !== 'open'}
        <button transition:fold class="btn round ghost" onclick={() => close(r, 'removed')} aria-label="Remove {r.title} from the list"><Icon name="trash" size={18} /></button>
      {:else}
        <button transition:fold class="btn" onclick={() => close(r, 'available')}>Mark added</button>
        <button transition:fold class="btn ghost" onclick={() => close(r, 'declined')}>Decline</button>
      {/if}
    </span>
  </li>
{/snippet}

{#if error || all?.length}
  <section transition:fold class="panel box">
    <h2 class="label">Requested titles</h2>
    {#if error}<p transition:fold class="dim">{error}</p>{/if}
    {#if open.length}
      <ul transition:fold>{#each open as r (r.id)}{@render row(r)}{/each}</ul>
      <p transition:fold class="dim small note">A request closes by itself when the title shows up in the library, and whoever asked gets told.</p>
    {/if}
    {#if closed.length}
      <button class="more" aria-expanded={answered} onclick={() => (answered = !answered)}>{answered ? 'Hide answered' : `Show answered (${closed.length})`}</button>
      {#if answered}<ul transition:fold>{#each closed as r (r.id)}{@render row(r)}{/each}</ul>{/if}
    {/if}
  </section>
{/if}

<style>
  .box { padding: 14px; border-radius: var(--radius-lg); }
  h2 { margin: 0 2px 4px; font-size: 15.5px; font-weight: 700; }
  .more { min-height: 36px; padding: 0 2px; color: var(--accent-text); font-size: 14px; font-weight: 600; }
  ul { list-style: none; margin: 0; padding: 0; overflow: hidden; }
  .req { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 12px; padding: 10px 0; }
  .req + .req { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .open { display: flex; align-items: center; gap: 14px; flex: 1 1 220px; min-width: 0; text-align: left; border-radius: var(--radius); }
  .art { flex: none; width: 48px; aspect-ratio: 2/3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .art :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .text { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
  .name { font-weight: 600; font-size: 16px; line-height: 1.25; }
  .small { font-size: 13px; }
  .acts { display: flex; gap: 6px; flex-wrap: wrap; }
  .note { margin: 8px 2px; line-height: 1.45; }
</style>
