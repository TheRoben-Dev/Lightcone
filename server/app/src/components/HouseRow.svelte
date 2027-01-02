<script lang="ts">
  // The audience's reactions to pick from.
  import { KINDS, names, type Throw } from '../lib/houseArt';
  import { still } from '../lib/motion';
  import HouseArt from './HouseArt.svelte';
  let { onpick, small = false }: { onpick: (kind: Throw) => void; small?: boolean } = $props();
  function pick(e: MouseEvent, kind: Throw) {
    onpick(kind);
    // The drawing jumps out of your hand.
    if (!still()) (e.currentTarget as HTMLElement).firstElementChild?.animate([{ transform: 'none' }, { transform: 'translateY(-9px) scale(1.18) rotate(-9deg)', offset: 0.35 }, { transform: 'none' }], { duration: 320, easing: 'cubic-bezier(0.3, 0.7, 0.3, 1)' });
  }
</script>

<div class="row" class:small>
  {#each KINDS as k (k)}<button type="button" onclick={(e) => pick(e, k)} aria-label={names[k]} title={names[k]}><span><HouseArt kind={k} size={small ? 24 : 29} /></span></button>{/each}
</div>

<style>
  .row { display: flex; justify-content: space-between; max-width: 420px; }
  button { flex: 1 1 42px; display: grid; place-items: center; min-width: 0; height: 42px; border-radius: 12px; transition: background 0.15s; }
  .small button { height: 34px; }
  span { display: block; transition: transform 0.18s var(--ease); }
  @media (hover: hover) { button:hover span { transform: translateY(-2px) scale(1.1); } }
</style>
