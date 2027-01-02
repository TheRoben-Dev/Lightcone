<script lang="ts">
  // On someone's page: how often they call what friends will give a title.
  import type { HitRate } from '../lib/social.svelte';
  let { rate }: { rate: HitRate } = $props();
</script>

<section class="panel">
  <span class="ring" style="--p: {rate.need ? 0 : rate.percent}"><b>{#if rate.need}?{:else}{rate.percent}<small>%</small>{/if}</b></span>
  <div>
    <h2>Hit rate</h2>
    <p>{`${rate.hits} of ${rate.count} ${rate.count === 1 ? 'guess' : 'guesses'} at friends’ ratings within half a star`}</p>
    <p class="dim">{rate.need ? `Only you see this. It shows on your page after ${rate.need} more.` : rate.spot ? `${rate.spot} spot on` : 'None spot on yet'}</p>
  </div>
</section>

<style>
  section { display: flex; align-items: center; gap: 20px; padding: 16px 22px; margin-bottom: 30px; border-radius: var(--radius-lg); }
  h2 { margin: 0 0 4px; font-size: 19px; }
  p { margin: 0; font-size: 15px; line-height: 1.45; }
  p.dim { font-size: 13.5px; }
  .ring { flex: none; display: grid; place-items: center; width: 84px; height: 84px; border-radius: 50%; background: radial-gradient(closest-side, var(--panel) 83%, transparent 84%), conic-gradient(var(--accent) calc(var(--p) * 1%), var(--line) 0); }
  .ring b { font-size: 24px; font-weight: 800; letter-spacing: -0.03em; }
  small { font-size: 13px; font-weight: 700; margin-left: 1px; }
</style>
