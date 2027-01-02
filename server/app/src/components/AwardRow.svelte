<script lang="ts">
  // The awards something got. A tap shows who gave them, and lets you give one.
  import { awards, awardOf, type Given } from '../lib/awards.svelte';
  import { flow } from '../lib/motion';
  import AwardArt from './AwardArt.svelte';

  let { about, given, to, mine, size = 26, quiet = false }: { about: string; given: Given[]; /** Whose it is. */ to: string; mine: boolean; size?: number; /** Only to look at: it stands in another button. */ quiet?: boolean } = $props();
  const all = $derived(awards.of(about, given));
</script>

{#snippet medals()}{#each all as g (g.kind)}<span class="g" title={quiet ? undefined : awardOf(g.kind)?.name}><AwardArt kind={g.kind} {size} />{#if g.count > 1}<b>{g.count}</b>{/if}</span>{/each}{/snippet}

{#if all.length}
  {#if quiet}<span class="row" use:flow>{@render medals()}</span>
  {:else}<button class="row" use:flow onclick={() => (awards.on = { about, to, mine, given: all })} aria-label="Awards">{@render medals()}</button>{/if}
{/if}

<style>
  .row { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 7px; text-align: left; }
  .g { display: inline-flex; align-items: center; gap: 3px; }
  b { font-size: 12.5px; font-weight: 700; font-variant-numeric: tabular-nums; }
  @media (hover: hover) { button .g { transition: translate 0.2s var(--ease); } button:hover .g { translate: 0 -2px; } }
</style>
