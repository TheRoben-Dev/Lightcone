<script lang="ts">
  // One friend and the stars you think they'll give it.
  import type { Ahead } from '../lib/guesses';
  import { fold } from '../lib/motion';
  import Icon from './Icon.svelte';
  import Stars from './Stars.svelte';

  let { name, ahead, value = $bindable(), ask = false }: { name: string; ahead: Ahead[string]; value: number; /** It stands alone, so it says what the stars are for. */ ask?: boolean } = $props();
  const shown = $derived(value || ahead.points);
</script>

{#if ahead.closed}
  {#if !ask}<div class="row"><b translate="no">{name}</b><span class="dim">{ahead.closed === 'rated' ? 'Has rated it already' : 'You’ve guessed already'}</span></div>{/if}
{:else}
  <div class="row" class:ask>
    <span class="n">{#if ask}<span>Guess what <span translate="no">{name}</span> will give it</span>{:else}<b translate="no">{name}</b>{/if}</span>
    {#if value}<button transition:fold type="button" class="x" onclick={() => (value = 0)} aria-label="Clear the guess" title="Clear the guess"><Icon name="x" size={15} /></button>{/if}
    <span class="st" role="group" aria-label="Guess for {name}"><Stars value={shown} size={25} onrate={(n) => (value = n)} /></span>
  </div>
{/if}

<style>
  .row { display: flex; align-items: center; gap: 6px; min-height: 46px; }
  .n, .row > b { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 15px; font-weight: 600; }
  .row > .dim { font-size: 13.5px; }
  .ask { flex-wrap: wrap; gap: 0 6px; }
  .ask .n { white-space: normal; flex-basis: 150px; font-size: 14px; font-weight: 500; line-height: 1.3; }
  .st { flex: none; margin-right: -9px; }
  .x { flex: none; display: grid; place-items: center; width: 40px; height: 44px; color: var(--dim); }
  .x:hover { color: var(--text); }
</style>
