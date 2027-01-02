<script lang="ts">
  // Large title header. On phones it carries the wordmark and the Settings button (no sidebar there).
  import { fold } from '../lib/motion';
  import type { Snippet } from 'svelte';
  import Icon from './Icon.svelte';
  import Avatar from './Avatar.svelte';
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { messages } from '../lib/messages.svelte';
  import { updates } from '../lib/updates.svelte';

  let { title, actions, back }: { title: string; actions?: Snippet; /** A page a level down: where its Back leads when there's nothing to go back to. */ back?: string } = $props();
</script>

<header class="ph">
  <div class="name">
    {#if back}<button class="btn round ghost" onclick={() => app.back(back)} aria-label="Back"><Icon name="back" /></button>{/if}
    <h1 class="label">{title}</h1>
  </div>
  <div class="act">
    {#if actions}{@render actions()}{/if}
    {#if app.size === 'compact'}
      <button transition:fold class="btn round ghost bell" onclick={() => messages.open()} aria-label="Messages" aria-haspopup="dialog"><Icon name="mail" />{#if messages.unread}<span transition:fold class="count">{messages.unread > 99 ? '99+' : messages.unread}</span>{/if}</button>
      <button transition:fold class="btn round ghost bell" onclick={() => (app.notices = true)} aria-label="Notifications" aria-haspopup="dialog"><Icon name="bell" />{#if notices.count}<span transition:fold class="count">{notices.count > 99 ? '99+' : notices.count}</span>{/if}</button>
      {#if !back}<button transition:fold class="btn round ghost bell" onclick={() => app.navigate('/settings')} aria-label={updates.ready ? 'Settings, update ready' : 'Settings'}><Icon name="settings" />{#if updates.ready}<span transition:fold class="ready"></span>{/if}</button>{/if}
      {#if app.account}
        <button transition:fold class="btn round ghost bell" onclick={() => (app.mine = true)} aria-label="You" aria-haspopup="dialog"><Avatar account={app.account} size={30} />{#if notices.got?.polls}<span transition:fold class="ready" title="A poll is waiting for your vote"></span>{/if}</button>
      {/if}
    {/if}
  </div>
</header>

<style>
  .bell { position: relative; }
  .count { position: absolute; top: 1px; left: calc(50% + 2px); min-width: 18px; padding: 0 5px; border-radius: 10px; background: var(--accent); color: var(--on-accent); font-size: 11px; font-weight: 700; line-height: 17px; text-align: center; }
  .ready { position: absolute; top: 5px; right: 5px; box-shadow: 0 0 0 2px var(--bg); width: 9px; height: 9px; border-radius: 50%; background: var(--accent); }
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
  .name { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .act {
    display: flex;
    gap: 6px;
    align-items: center;
  }
  @media (max-width: 599px) { .act { gap: 0; } }
</style>
