<script lang="ts">
  // The menu on your own name: your page first, then what is yours to use. Beside the side menu, a sheet on phones and TVs.
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { addMedia, ballot, MENU } from '../lib/places';
  import { pagePath } from '../lib/social.svelte';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';
  import SidePop from './SidePop.svelte';

  const rows = $derived(MENU.filter((p) => p !== addMedia || app.account?.mayUpload));
  const mine = $derived(app.account ? pagePath(app.account.username) : '');
  /** The page in the window, behind an open title. */
  const here = $derived(app.here.name === 'u' ? pagePath(app.here.params.name) : '/' + app.here.name);

  function go(path: string) {
    app.mine = false;
    if (here.toLowerCase() !== path.toLowerCase()) app.navigate(path);
    else if (app.titled) app.closeTitle();
    else window.scrollTo({ top: 0, behavior: 'smooth' });
  }
</script>

{#snippet none()}{/snippet}

<SidePop open={app.mine && !!app.account} onclose={() => (app.mine = false)} title="You" pop="me" menu head={none}>
  {#if app.account}
    <div class="list">
      <button class="row me" class:on={here.toLowerCase() === mine.toLowerCase()} onclick={() => go(mine)}>
        <Avatar account={app.account} size={40} />
        <span class="who"><b translate="no">{app.account.name}</b><span class="dim">My page</span></span>
      </button>
      <hr />
      {#each rows as p (p.id)}
        <button class="row" class:on={here === p.path} onclick={() => go(p.path)}>
          <Icon name={p.icon} size={21} /><span>{p.label}</span>
          {#if p === ballot && notices.got?.polls}<span class="count hot" title="A poll is waiting for your vote">{notices.got.polls}</span>
          {:else if p === ballot && notices.got?.wishes}<span class="count" title="Open requests">{notices.got.wishes}</span>{/if}
        </button>
      {/each}
    </div>
  {/if}
</SidePop>

<style>
  .list { display: flex; flex-direction: column; gap: 2px; }
  .row { display: flex; align-items: center; gap: 14px; width: 100%; min-height: 46px; padding: 0 12px; border-radius: var(--radius); font-size: 15px; font-weight: 550; text-align: left; transition: background-color 0.15s; }
  .row :global(svg) { color: var(--dim); }
  .row.on { background: rgba(var(--accent-rgb), 0.18); }
  .row.on :global(svg) { color: var(--accent-text); }
  @media (hover: hover) { .row:not(.on):hover { background: rgba(var(--text-rgb), 0.07); } }
  .row:active { background: var(--panel-hi); }
  .me { min-height: 58px; padding: 0 10px; gap: 12px; }
  .who { display: grid; gap: 1px; min-width: 0; }
  .who b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 15.5px; font-weight: 650; }
  .who .dim { font-size: 13px; font-weight: 500; }
  hr { width: calc(100% - 20px); margin: 5px 10px; border: 0; border-top: 1px solid var(--line); }
  .count { margin-left: auto; min-width: 22px; padding: 0 7px; border-radius: 11px; background: rgba(var(--text-rgb), 0.1); font-size: 12.5px; font-weight: 650; line-height: 22px; text-align: center; font-variant-numeric: tabular-nums; }
  .hot { background: var(--accent); color: var(--on-accent); }
  @media (max-width: 599.9px) { .row { min-height: 54px; font-size: 16px; } .me { min-height: 64px; } }
</style>
