<script lang="ts">
  // The notifications pop-up: what happened, and beside it the titles people asked for.
  import { untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { appear } from '../lib/motion';
  import NoticeList from './NoticeList.svelte';
  import RequestList from './RequestList.svelte';

  const wishes = $derived(notices.got?.wishes ?? null);
  const both = $derived(wishes !== null || notices.tab === 'requests');
  const tab = $derived(both ? notices.tab : 'news');
  const waits = $derived(notices.got ? notices.got.unseen + notices.got.follows + notices.got.polls : 0);
  // Opened from the bell it starts with the news again.
  $effect(() => () => untrack(() => (notices.tab = 'news')));
  $effect(() => { void app.dirty; void tab; untrack(() => void notices.refresh(true)); });
</script>

{#if both}
  <div class="tabs" role="tablist">
    <button role="tab" aria-selected={tab === 'news'} class:on={tab === 'news'} onclick={() => (notices.tab = 'news')}>Notifications{#if waits && tab !== 'news'}<span in:appear class="n hot">{waits}</span>{/if}</button>
    <button role="tab" aria-selected={tab === 'requests'} class:on={tab === 'requests'} onclick={() => (notices.tab = 'requests')}>Requests{#if wishes}<span in:appear class="n">{wishes}</span>{/if}</button>
  </div>
{/if}
{#key tab}<div in:appear>{#if tab === 'news'}<NoticeList />{:else}<RequestList />{/if}</div>{/key}

<style>
  .tabs { display: grid; grid-template-columns: 1fr 1fr; gap: 4px; margin-bottom: 12px; padding: 4px; border-radius: 999px; background: rgba(var(--text-rgb), 0.06); }
  .tabs button { display: flex; align-items: center; justify-content: center; gap: 8px; min-height: 40px; padding: 0 10px; border-radius: 999px; font-size: 14.5px; font-weight: 600; color: var(--dim); transition: background-color 0.2s, color 0.2s; }
  .tabs .on { background: var(--panel-hi); color: var(--text); box-shadow: 0 1px 4px rgba(0, 0, 0, 0.3); }
  .n { min-width: 20px; height: 20px; padding: 0 6px; border-radius: 10px; background: rgba(var(--text-rgb), 0.12); font-size: 12px; line-height: 20px; text-align: center; font-variant-numeric: tabular-nums; }
  .hot { background: var(--accent); color: var(--on-accent); }
</style>
