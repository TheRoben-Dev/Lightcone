<script lang="ts">
  // Finding someone by name. Nobody shows before at least two letters are typed.
  import { app } from '../lib/store.svelte';
  import { socialApi, type Person } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import FollowButton from './FollowButton.svelte';
  import Icon from './Icon.svelte';
  import PersonLine from './PersonLine.svelte';

  let q = $state('');
  let found = $state.raw<Person[] | null>(null);
  let timer = 0;
  function typed() {
    clearTimeout(timer);
    const words = q.trim();
    if (words.replace(/^@/, '').length < 2) return void (found = null);
    timer = window.setTimeout(async () => {
      try {
        const got = await socialApi.find(words);
        if (words === q.trim()) found = got;
      } catch (e) {
        app.notify((e as Error).message, 'error');
      }
    }, 180);
  }
</script>

<label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Name or user name" aria-label="Find people" autocomplete="off" autocapitalize="off" spellcheck="false" bind:value={q} oninput={typed} /></label>
{#if found}
  <div transition:fold>
    {#if found.length}
      <div use:flow>{#each found as p (p.id)}<PersonLine person={p}><FollowButton person={p} onchange={(n) => (found = found!.map((x) => (x.id === n.id ? n : x)))} /></PersonLine>{/each}</div>
    {:else}<p in:appear class="dim none">Nobody here by that name.</p>{/if}
  </div>
{:else}
  <p transition:fold class="dim none">Type at least two letters of their name.</p>
{/if}

<style>
  .find { position: relative; display: block; color: var(--dim); margin-bottom: 4px; }
  .find :global(svg) { position: absolute; left: 13px; top: 14px; pointer-events: none; }
  .find .input { min-height: 46px; padding-left: 40px; color: var(--text); font-size: 16px; background: var(--panel-hi); }
  .none { margin: 8px 2px 6px; font-size: 13.5px; }
</style>
