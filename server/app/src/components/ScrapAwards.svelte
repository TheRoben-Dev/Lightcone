<script lang="ts">
  // The album page with the awards you were given: a sticker for each kind, how many, and who from.
  import { awardOf, type AwardKind, type Got } from '../lib/awards.svelte';
  import { flow } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import Sticker from './Sticker.svelte';

  let { got }: { got: Got[] } = $props();
  const kinds = $derived.by(() => {
    const m = new Map<AwardKind, Got[]>();
    for (const g of got) m.set(g.kind, [...(m.get(g.kind) ?? []), g]);
    return [...m].filter(([k]) => awardOf(k)).map(([kind, all]) => ({ kind, n: all.length, by: [...new Set(all.map((g) => g.by).filter((b) => !!b))] as string[] })).sort((a, b) => b.n - a.n);
  });
</script>

<h2 class="hand">Your awards</h2>
<ul use:flow>
  {#each kinds as k (k.kind)}
    <li>
      <span class="pic"><Sticker kind={k.kind} seed={k.kind + 'page'} size={app.size === 'compact' ? 78 : 92} /><b class="hand" aria-label="{k.n} of them" translate="no">×{k.n}</b></span>
      <span class="name hand">{awardOf(k.kind)?.name}</span>
      {#if k.by.length}<span class="by dim"><span>from</span>{' '}<span translate="no">{k.by.slice(0, 2).join(', ')}</span>{#if k.by.length > 2}{' '}<span>{`and ${k.by.length - 2} more`}</span>{/if}</span>{/if}
    </li>
  {/each}
</ul>

<style>
  h2 { margin: 0 0 20px; font-size: 34px; font-weight: 600; line-height: 1; rotate: -1.2deg; transform-origin: 0 100%; }
  ul { list-style: none; margin: 0; padding: 0; display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 26px 14px; }
  li { display: grid; justify-items: center; align-content: start; gap: 2px; min-width: 0; text-align: center; }
  .pic { position: relative; display: block; margin-bottom: 9px; }
  /* The count, on a torn bit of paper. */
  b { position: absolute; right: -19px; bottom: -7px; min-width: 38px; padding: 1px 9px 3px; rotate: -6deg; font-size: 24px; font-weight: 700; line-height: 1.05; color: #2b2320; background: #f3ead6; clip-path: polygon(2% 8%, 22% 0, 48% 6%, 76% 1%, 99% 9%, 96% 46%, 100% 92%, 74% 100%, 46% 94%, 20% 100%, 0 90%, 4% 50%); }
  .name { font-size: 23px; line-height: 1.05; font-weight: 600; }
  .by { font-size: 12.5px; line-height: 1.35; overflow-wrap: anywhere; }
  @media (max-width: 599px) { ul { grid-template-columns: repeat(auto-fill, minmax(98px, 1fr)); gap: 24px 8px; } .name { font-size: 21px; } }
</style>
