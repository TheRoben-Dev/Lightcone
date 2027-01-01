<script lang="ts">
  // How your stars line up with someone's you follow, what you both loved, and where you part ways.
  import { app, itemPath } from '../lib/store.svelte';
  import type { Taste, TasteTitle } from '../lib/social.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';

  let { taste, name }: { taste: Taste; name: string } = $props();
  const word = $derived((taste.percent ?? 0) >= 90 ? 'Two seats, one taste' : (taste.percent ?? 0) >= 75 ? 'You’d agree on most nights' : (taste.percent ?? 0) >= 55 ? 'Enough to argue about' : 'Opposite ends of the row');
</script>

{#snippet title(t: TasteTitle)}
  <button class="t" disabled={!t.page} onclick={() => app.navigate(itemPath(t.page!))} aria-label={t.title} data-raw>
    <span class="pic">{#if t.poster}<Cover src={t.poster} />{/if}</span>
    <span class="x"><b translate="no">{t.title}</b><span class="dim s"><span><span>You</span> {t.mine}<Icon name="star" size={11} /></span><span><span translate="no">{name}</span> {t.theirs}<Icon name="star" size={11} /></span></span></span>
  </button>
{/snippet}

<section class="panel">
  {#if taste.percent != null}
    <div class="sum">
      <span class="ring" style="--p: {taste.percent}"><b>{taste.percent}<small>%</small></b></span>
      <div><h2>Taste match</h2><p>{word}</p><p class="dim">{`From ${taste.common} titles you both rated`}</p></div>
    </div>
    {#if taste.loved.length}<div class="col"><h3 class="dim">You both loved</h3>{#each taste.loved.slice(0, 3) as t}{@render title(t)}{/each}</div>{/if}
    {#if taste.apart.length}<div class="col"><h3 class="dim">You disagree most on</h3>{#each taste.apart as t}{@render title(t)}{/each}</div>{/if}
  {:else}
    <div class="sum"><span class="ring" style="--p: 0"><b>?</b></span><div><h2>Taste match</h2><p class="dim">{taste.need === 1 ? 'Shows once you’ve both rated 1 more title.' : `Shows once you’ve both rated ${taste.need} more titles.`}</p></div></div>
  {/if}
</section>

<style>
  section { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 270px), 1fr)); gap: 18px 34px; padding: 20px 22px; margin-bottom: 30px; border-radius: var(--radius-lg); }
  .sum { display: flex; align-items: center; gap: 20px; }
  h2 { margin: 0 0 4px; font-size: 19px; }
  p { margin: 0; font-size: 15px; line-height: 1.45; }
  p.dim { font-size: 13.5px; }
  h3 { margin: 0 0 4px; font-size: 13px; font-weight: 650; }
  .ring { flex: none; display: grid; place-items: center; width: 104px; height: 104px; border-radius: 50%; background: radial-gradient(closest-side, var(--panel) 83%, transparent 84%), conic-gradient(var(--accent) calc(var(--p) * 1%), var(--line) 0); }
  .ring b { font-size: 30px; font-weight: 800; letter-spacing: -0.03em; }
  small { font-size: 15px; font-weight: 700; margin-left: 1px; }
  .col { min-width: 0; }
  .t { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 50px; padding: 4px 0; text-align: left; }
  .pic { flex: none; width: 30px; aspect-ratio: 2 / 3; border-radius: 4px; overflow: hidden; background: var(--panel-hi); }
  .x { min-width: 0; display: grid; gap: 1px; }
  .x > b { font-size: 14.5px; font-weight: 650; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { display: flex; gap: 12px; font-size: 13px; }
  .s > span { display: inline-flex; align-items: center; gap: 3px; }
  .s :global(svg) { fill: var(--accent); color: var(--accent); }
  @media (hover: hover) { .t:not(:disabled):hover .x > b { text-decoration: underline; text-underline-offset: 3px; } }
</style>
