<script lang="ts">
  // The most wanted titles on the Search page, each with its vote. The whole list is beside the notifications.
  import { sideways } from '../lib/sideways';
  import { app, itemPath } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { requests } from '../lib/requests.svelte';
  import { seasonList } from '../lib/actions';
  import { flow, fold } from '../lib/motion';
  import Cover from './Cover.svelte';
  import VoteButton from './VoteButton.svelte';

  $effect(() => { void app.dirty; void requests.load(); });
  const top = $derived(requests.open.slice(0, 20));
  function all() {
    notices.tab = 'requests';
    app.notices = true;
  }
</script>

{#if top.length}
  <section transition:fold>
    <header><h2 class="label">Requested, most wanted first</h2><button class="more label" data-pop="notices" onclick={all}>See all</button></header>
    <div class="scroll-x row" use:sideways use:flow>
      {#each top as r (r.id)}
        <div class="one">
          <button class="open" onclick={() => app.navigate(itemPath(r.itemId))} aria-label={r.title} data-raw data-tilt>
            <span class="art chamfer">{#if r.poster}<Cover src={r.poster} />{:else}<span class="t" translate="no">{r.title}</span>{/if}</span>
          </button>
          <span class="name" translate="no">{r.title}</span>
          <span class="dim s">{#if r.seasons.length}<span>{seasonList(r.seasons).replace('s', 'S')}</span>{:else}<span>{r.year ?? ''}</span>{/if}</span>
          <VoteButton {r} small />
        </div>
      {/each}
    </div>
  </section>
{/if}

<style>
  section { margin-bottom: 26px; }
  header { display: flex; align-items: baseline; justify-content: space-between; gap: 12px; padding: 0 var(--gutter); }
  h2 { margin: 0 0 12px; font-size: 19px; }
  .more { min-height: 40px; color: var(--accent-text); font-size: 14px; font-weight: 600; white-space: nowrap; }
  .row { display: flex; gap: 14px; padding: 2px var(--gutter) 6px; }
  .one { flex: 0 0 132px; display: grid; align-content: start; justify-items: start; gap: 3px; min-width: 0; }
  .open { width: 100%; }
  .art { display: grid; place-items: center; aspect-ratio: 2 / 3; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); margin-bottom: 5px; }
  .art :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .t { padding: 8px; font-weight: 600; text-align: center; }
  .name { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; font-size: 14.5px; }
  .s { max-width: 100%; min-height: 18px; margin-bottom: 5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; }
  @media (min-width: 1100px) { .one { flex-basis: 150px; } }
</style>
