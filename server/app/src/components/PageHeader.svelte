<script lang="ts">
  // Large title header. On phones it carries the wordmark and the Settings button (no sidebar there).
  import { fold } from '../lib/motion';
  import type { Snippet } from 'svelte';
  import Icon from './Icon.svelte';
  import Avatar from './Avatar.svelte';
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';

  let { title, actions }: { title: string; actions?: Snippet } = $props();
</script>

<header class="ph">
  <h1 class="label">{title}</h1>
  <div class="act">
    {#if actions}{@render actions()}{/if}
    {#if app.size === 'compact'}
      <button transition:fold class="btn round ghost bell" onclick={() => (app.notices = true)} aria-label="Notifications" aria-haspopup="dialog"><Icon name="bell" />{#if notices.count}<span transition:fold class="count">{notices.count > 99 ? '99+' : notices.count}</span>{/if}</button>
      {#if app.account?.mayUpload}
        <button transition:fold class="btn round ghost" onclick={() => app.navigate('/add')} aria-label="Add media"><Icon name="upload" /></button>
      {/if}
      <button transition:fold class="btn round ghost" onclick={() => app.navigate('/settings')} aria-label="Settings"><Icon name="settings" /></button>
      {#if app.account}
        <button transition:fold class="btn round ghost" onclick={() => (app.switching = true)} aria-label="Switch profile"><Avatar account={app.account} size={30} /></button>
      {/if}
    {/if}
  </div>
</header>

<style>
  .bell { position: relative; }
  .count { position: absolute; top: 1px; left: calc(50% + 2px); min-width: 18px; padding: 0 5px; border-radius: 10px; background: var(--accent); color: var(--on-accent); font-size: 11px; font-weight: 700; line-height: 17px; text-align: center; }
  .ph {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: calc(14px + var(--safe-top)) var(--gutter) 12px;
  }
  h1 {
    margin: 0;
    font-size: clamp(28px, 4.2vw, 38px);
    font-weight: 800;
    letter-spacing: -0.02em;
  }
  :global(html[data-theme='nightgrid']) h1,
  :global(html[data-theme='terminal']) h1 {
    letter-spacing: 0.06em;
  }
  @media (min-width: 900px) {
    .ph { padding-top: calc(26px + var(--safe-top)); padding-bottom: 18px; }
    h1 { font-size: 34px; }
  }
  .act {
    display: flex;
    gap: 6px;
    align-items: center;
  }
</style>
