<script lang="ts">
  // Who sees what you watch: on or off, and the titles kept out of it.
  import { flow, fold } from '../lib/motion';
  import { watching } from '../lib/watching.svelte';
  import Cover from './Cover.svelte';
  import Toggle from './Toggle.svelte';
  void watching.load();
  const m = $derived(watching.mine);
</script>

{#if m}
  <Toggle label="Show friends what you’re watching" hint={m.on ? 'People you follow who follow you back see it while it’s on, and can ask to join. Hide a title from its ··· menu.' : 'Nobody sees what you’re watching.'} checked={m.on} onchange={(on) => void watching.save({ on })} />
  {#if m.hidden.length && m.on}
    <div transition:fold class="hid">
      <span class="dim">Hidden titles</span>
      <div use:flow>
        {#each m.hidden as h (h.id)}
          <div class="one"><span class="pic">{#if h.poster}<Cover src={h.poster} />{/if}</span><span class="n" translate="no">{h.title}</span><button class="btn small" onclick={() => watching.save({ show: h.id })} aria-label="Show {h.title} again">Show again</button></div>
        {/each}
      </div>
    </div>
  {/if}
{/if}

<style>
  .hid { padding: 4px 16px 12px; font-size: 13px; }
  .one { display: flex; align-items: center; gap: 12px; padding: 7px 0; font-size: 15px; }
  .pic { flex: none; width: 30px; aspect-ratio: 2 / 3; border-radius: 4px; overflow: hidden; background: var(--panel-hi); }
  .n { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
</style>
