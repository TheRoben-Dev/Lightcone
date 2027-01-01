<script lang="ts">
  // Titles people asked for, most wanted first. Everyone votes; admins answer, and only they see who wants what.
  import { locale } from '../lib/i18n.svelte';
  import { api, type MediaRequest } from '../lib/api';
  import { appear, flow, fold } from '../lib/motion';
  import { requests } from '../lib/requests.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import VoteButton from './VoteButton.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { seasonList } from '../lib/actions';

  let answered = $state(false);
  let shown = $state(20);
  $effect(() => { void app.dirty; void requests.load(); });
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
  <li class="req">
    <button class="open" onclick={() => { app.notices = false; app.navigate(itemPath(r.itemId)); }}>
      <span class="art">{#if r.poster}<Cover src={r.poster} />{/if}</span>
      <span class="text">
        <span class="name" translate="no">{r.title}{#if r.year}<span class="dim">{' '}({r.year})</span>{/if}</span>
        {#if r.seasons.length}<span class="small">{seasonList(r.seasons).replace('s', 'S')}</span>{/if}
        {#if r.people.length}<span class="dim small" translate="no">{r.people.join(', ')}</span>{/if}
        <span class="dim small"><span>{day(r.asked)}</span>{#if r.status !== 'open'} · <span>{r.status === 'available' ? 'In Lightcone' : 'Declined'}</span>{/if}</span>
      </span>
    </button>
    {#if r.status === 'open'}<VoteButton {r} />
    {:else}<button class="btn round ghost" onclick={() => close(r, 'removed')} aria-label="Remove {r.title} from the list"><Icon name="trash" size={18} /></button>{/if}
    {#if r.status === 'open' && app.isAdmin}
      <span class="acts">
        <button class="btn" onclick={() => close(r, 'available')}>Mark added</button>
        <button class="btn ghost" onclick={() => close(r, 'declined')}>Decline</button>
      </span>
    {/if}
  </li>
{/snippet}

{#if requests.error && !requests.all}
  <p in:appear class="dim none">{requests.error}</p>
{:else if requests.all}
  {#if requests.open.length}
    <p in:appear class="dim small note">Vote for what you want to see next. You’ll hear when it’s here.</p>
    <ul use:flow>{#each requests.open.slice(0, shown) as r (r.id)}{@render row(r)}{/each}</ul>
    {#if requests.open.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 20)}>Show more</button>{/if}
  {:else}
    <div in:appear class="none dim"><Icon name="film" size={30} /><p>No open requests. Find a title in Search and ask for it, and everyone can vote for it here.</p><button class="btn" onclick={() => { app.notices = false; app.navigate('/search'); }}>Go to Search</button></div>
  {/if}
  {#if requests.closed.length}
    <button class="more" aria-expanded={answered} onclick={() => (answered = !answered)}>{answered ? 'Hide answered' : `Show answered (${requests.closed.length})`}</button>
    {#if answered}<div transition:fold><ul use:flow>{#each requests.closed as r (r.id)}{@render row(r)}{/each}</ul></div>{/if}
  {/if}
{/if}

<style>
  .more { min-height: 36px; padding: 0 2px; color: var(--accent-text); font-size: 14px; font-weight: 600; }
  ul { list-style: none; margin: 0; padding: 0; overflow: hidden; }
  .req { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 12px; padding: 10px 2px; }
  .req + .req { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .open { display: flex; align-items: center; gap: 14px; flex: 1 1 0; min-width: 0; text-align: left; border-radius: var(--radius); }
  .art { flex: none; width: 48px; aspect-ratio: 2/3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .art :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .text { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
  .name { font-weight: 600; font-size: 16px; line-height: 1.25; }
  .small { font-size: 13px; }
  .acts { display: flex; gap: 6px; flex-wrap: wrap; flex-basis: 100%; padding-left: 62px; }
  .acts .btn { min-height: 38px; padding: 0 14px; font-size: 14px; }
  .none { display: grid; justify-items: center; gap: 10px; padding: 26px 20px 18px; text-align: center; }
  .none p { margin: 0; max-width: 34ch; line-height: 1.45; }
  .note { margin: 0 2px 4px; line-height: 1.45; }
</style>
