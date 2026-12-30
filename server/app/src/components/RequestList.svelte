<script lang="ts">
  // Titles people asked for. The owner and admins see everyone's and can answer; others see their own.
  import { locale } from '../lib/i18n.svelte';
  import { api, type MediaRequest } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { slide } from 'svelte/transition';
  import { fold, still } from '../lib/motion';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Notifications from './Notifications.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { seasonList, withdrawRequest } from '../lib/actions';

  let all = $state.raw<MediaRequest[] | null>(peek<MediaRequest[]>(paths.requests) ?? null);
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<MediaRequest[]>(paths.requests).then((r) => { if (r) all = r.data; error = ''; }).catch((e) => (error = e.message));
  });
  const open = $derived(all?.filter((r) => r.status === 'open') ?? []);
  const closed = $derived(all?.filter((r) => r.status !== 'open') ?? []);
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
    <button class="open" onclick={() => { app.requests = false; app.navigate(itemPath(r.itemId)); }}>
      <span class="art">{#if r.poster}<Cover src={r.poster} />{/if}</span>
      <span class="text">
        <span class="name" translate="no">{r.title}{#if r.year}<span transition:fold class="dim">{' '}({r.year})</span>{/if}</span>
        {#if r.seasons.length}<span transition:fold class="small">{seasonList(r.seasons).replace('s', 'S')}</span>{/if}
        <span class="dim small">{r.people.length ? `${r.people.join(', ')} · ` : ''}{day(r.asked)}{r.status === 'available' ? ' · In Lightcone' : r.status === 'declined' ? ' · Declined' : ''}</span>
      </span>
    </button>
    <span class="acts">
      {#if r.status !== 'open'}
        {#if app.isAdmin}<button transition:fold class="btn round ghost" onclick={() => close(r, 'removed')} aria-label="Remove {r.title} from the list"><Icon name="trash" size={18} /></button>{/if}
      {:else}
        {#if app.isAdmin}
          <button transition:fold class="btn" onclick={() => close(r, 'available')}>Mark added</button>
          <button transition:fold class="btn ghost" onclick={() => close(r, 'declined')}>Decline</button>
        {/if}
        {#if r.mine}<button transition:fold class="btn ghost" onclick={() => withdrawRequest(r.id)}>Take back</button>{/if}
      {/if}
    </span>
  </li>
{/snippet}

<div class="wrap">
  {#if error}<p transition:fold class="dim">{error}</p>{/if}
  {#if all && !all.length}
    <p transition:fold class="dim none">{app.isAdmin ? 'Nobody has asked for anything yet.' : 'You haven’t asked for anything yet.'} Find a title in Search and press Request.</p>
  {/if}
  {#if open.length}<ul transition:fold class="panel">{#each open as r (r.id)}{@render row(r)}{/each}</ul>{/if}
  {#if closed.length}
    <h2 transition:fold class="label">Answered</h2>
    <ul transition:fold class="panel">{#each closed as r (r.id)}{@render row(r)}{/each}</ul>
  {/if}
  {#if open.length}<p transition:fold class="dim small note">A request closes by itself when the title shows up in the library, and whoever asked gets told.</p>{/if}
  <Notifications />
</div>

<style>
  h2 { margin: 18px 4px 8px; font-size: 15px; }
  .wrap > :global(.group) { margin-top: 14px; }
  .wrap :global(.panel) { background: rgba(var(--text-rgb), 0.05); }
  ul { list-style: none; margin: 0; padding: 0; overflow: hidden; }
  .req { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 12px; padding: 10px 12px; }
  .req + .req { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .open { display: flex; align-items: center; gap: 14px; flex: 1 1 220px; min-width: 0; text-align: left; border-radius: var(--radius); }
  .art { flex: none; width: 48px; aspect-ratio: 2/3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .art :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .text { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
  .name { font-weight: 600; font-size: 16px; line-height: 1.25; }
  .small { font-size: 13px; }
  .acts { display: flex; gap: 6px; flex-wrap: wrap; }
  .none { margin: 4px 4px 0; line-height: 1.5; }
  .note { margin: 12px 4px; }
</style>
