<script lang="ts">
  // Navigation that follows the window's size class: a bottom tab bar on phones in portrait, an icon
  // rail in between, and the desktop's full sidebar on iPad.
  import Icon from './Icon.svelte';
  import Avatar from './Avatar.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';

  const tabs = $derived([
    { id: 'home', path: '/', label: 'Home', icon: 'home' },
    { id: 'movies', path: '/movies', label: 'Movies', icon: 'film' },
    { id: 'shows', path: '/shows', label: 'Shows', icon: 'tv' },
    ...(app.settings?.musicTab ? [{ id: 'music', path: '/music', label: 'Music', icon: 'music' }] : []),
    ...(app.clips ? [{ id: 'clips', path: '/clips', label: 'Clips', icon: 'gamepad' }] : []),
    { id: 'watchlist', path: '/watchlist', label: 'Watchlist', icon: 'bookmark' },
    { id: 'memories', path: '/memories', label: 'Memories', icon: 'ticket' },
    { id: 'search', path: '/search', label: 'Search', icon: 'search' },
  ]);
  const current = $derived(app.route.name === 'item' ? '' : app.route.name === 'clip' ? 'clips' : app.route.name);

  function go(path: string, id: string) {
    if (current === id && app.route.name !== 'clip') {
      window.scrollTo({ top: 0, behavior: 'smooth' });
      return;
    }
    sound.play('tab');
    app.navigate(path);
  }
</script>

{#if app.size === 'compact'}
  <nav class="tabbar" class:tight={tabs.length > 6} class:packed={tabs.length > 7} aria-label="Main">
    {#each tabs as t (t.id)}
      <button class="tab" class:on={current === t.id} onclick={() => go(t.path, t.id)} aria-label={t.label}>
        <Icon name={t.icon} size={23} />
        <span class="label">{t.label}</span>
      </button>
    {/each}
  </nav>
{:else}
  <nav class="side" class:rail={app.size === 'medium'} aria-label="Main">
    {#if app.size === 'regular'}
      <button class="brand" onclick={() => go('/', 'home')} aria-label="Home">
        <span class="word label">{app.theme.wordmark}</span>
      </button>
    {:else}
      <div class="brand-gap"></div>
    {/if}
    <div class="items">
      {#each tabs as t (t.id)}
        <button class="item" class:on={current === t.id} onclick={() => go(t.path, t.id)} aria-label={t.label} title={t.label}>
          <span class="glow"></span>
          <Icon name={t.icon} />
          {#if app.size === 'regular'}<span class="label">{t.label}</span>{/if}
        </button>
      {/each}
    </div>
    {#if app.account?.mayUpload}
      <button class="item" class:on={current === 'add'} onclick={() => go('/add', 'add')} aria-label="Add media" title="Add media">
        <span class="glow"></span>
        <Icon name="upload" />
        {#if app.size === 'regular'}<span class="label">Add media</span>{/if}
      </button>
    {/if}
    <button class="item" class:on={current === 'settings'} onclick={() => go('/settings', 'settings')} aria-label="Settings" title="Settings">
      <span class="glow"></span>
      <Icon name="settings" />
      {#if app.size === 'regular'}<span class="label">Settings</span>{/if}
    </button>
    {#if app.account}
      <button class="item who" onclick={() => (app.switching = true)} aria-label="Switch profile" title="Switch profile">
        <Avatar account={app.account} size={app.size === 'regular' ? 28 : 30} />
        {#if app.size === 'regular'}<span class="label" translate="no">{app.account.name}</span>{/if}
      </button>
    {/if}
  </nav>
{/if}

<style>
  .tabbar {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 50;
    display: flex;
    justify-content: space-around;
    padding: 6px calc(4px + var(--safe-right)) calc(4px + var(--safe-bottom)) calc(4px + var(--safe-left));
    background: color-mix(in srgb, var(--bg) 72%, transparent);
    backdrop-filter: blur(24px) saturate(1.5);
    -webkit-backdrop-filter: blur(24px) saturate(1.5);
    border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
  }
  .tab {
    flex: 1;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 3px;
    min-height: 50px;
    padding-top: 4px;
    color: var(--dim);
    font-size: 10.5px;
    font-weight: 600;
    transition: color 0.2s, transform 0.2s var(--ease);
  }
  .tight .tab {
    font-size: 9.5px;
  }
  /* Eight tabs don't fit with names on a phone: only the open one shows its name. */
  .packed .tab:not(.on) .label {
    display: none;
  }
  .packed .tab {
    justify-content: center;
  }
  .tab:active {
    transform: scale(0.9);
  }
  .tab.on {
    color: var(--accent-text);
  }
  .tab.on :global(svg) {
    filter: drop-shadow(0 0 8px rgba(var(--accent-rgb), 0.55));
  }

  .side {
    position: fixed;
    top: 0;
    bottom: 0;
    left: 0;
    z-index: 50;
    width: calc(232px + var(--safe-left));
    padding: calc(18px + var(--safe-top)) 14px calc(18px + var(--safe-bottom)) calc(14px + var(--safe-left));
    display: flex;
    flex-direction: column;
    gap: 6px;
    background: color-mix(in srgb, var(--panel) 55%, transparent);
    backdrop-filter: blur(28px) saturate(1.3);
    -webkit-backdrop-filter: blur(28px) saturate(1.3);
    border-right: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
  }
  .side.rail {
    width: calc(76px + var(--safe-left));
    align-items: center;
    padding-left: calc(10px + var(--safe-left));
    padding-right: 10px;
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 6px 10px 22px;
  }
  .brand-gap { height: 16px; }
  .word {
    font-weight: 800;
    letter-spacing: 0.18em;
    font-size: 14px;
  }
  .items {
    display: flex;
    flex-direction: column;
    gap: 4px;
    flex: 1;
  }
  .item {
    position: relative;
    display: flex;
    align-items: center;
    gap: 14px;
    min-height: 46px;
    padding: 0 14px;
    border-radius: var(--radius);
    color: var(--dim);
    font-weight: 600;
    font-size: 15px;
    transition: color 0.2s, background-color 0.2s;
  }
  .rail .item {
    padding: 0;
    width: 52px;
    justify-content: center;
  }
  .item:hover {
    color: var(--text);
  }
  .item.on {
    color: var(--bright);
  }
  .glow {
    position: absolute;
    inset: 0;
    border-radius: inherit;
    background: linear-gradient(90deg, rgba(var(--accent-rgb), 0.28), rgba(var(--accent-rgb), 0.08));
    box-shadow: inset 3px 0 0 var(--accent);
    opacity: 0;
    transform: scaleX(0.92);
    transition: opacity 0.25s var(--ease), transform 0.35s var(--ease);
    z-index: -1;
  }
  .item.on .glow {
    opacity: 1;
    transform: none;
  }
</style>
