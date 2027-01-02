<script lang="ts">
  // Over the film: everything people throw in a watch party, or left in the film, and who did it.
  import { untrack } from 'svelte';
  import { fade, fly } from 'svelte/transition';
  import { House, placeOf, type Throw } from '../lib/house';
  import { still } from '../lib/motion';
  import { room } from '../lib/party.svelte';
  import HouseArt from './HouseArt.svelte';
  let { from = room }: { /** Who says what flies. */ from?: { thrown: typeof room.thrown } } = $props();
  let canvas: HTMLCanvasElement;
  let tags = $state<{ key: number; kind: Throw; name: string; x: number; calm: boolean; big: boolean }[]>([]);
  let keys = 0;
  $effect(() => {
    const source = from;
    let house: House | null = null;
    // Without a graphics card to draw on, the picture and the name still show.
    try { if (!untrack(still)) house = new House(canvas); } catch { house = null; }
    const hear: typeof room.thrown = (kind, name, seed, big) => {
      const calm = still() || !house;
      if (!calm) house!.add(kind, seed, big);
      if (!calm && !name) return;
      const key = ++keys;
      tags = [...tags.slice(-5), { key, kind, name, x: placeOf(seed), calm, big }];
      setTimeout(() => (tags = tags.filter((t) => t.key !== key)), 2000);
    };
    const lost = () => (house = null);
    canvas.addEventListener('webglcontextlost', lost);
    source.thrown = hear;
    return () => {
      canvas.removeEventListener('webglcontextlost', lost);
      house?.stop();
      if (source.thrown === hear) source.thrown = null;
    };
  });
</script>

<canvas bind:this={canvas} aria-hidden="true"></canvas>
<div class="who" aria-hidden="true">
  {#each tags as t (t.key)}
    <div class="tag" style:left="{t.x * 100}%" in:fly={{ y: still() ? 0 : 14, duration: 160 }} out:fade={{ duration: 240 }}>
      {#if t.calm}<HouseArt kind={t.kind} size={t.big ? 112 : 64} />{/if}
      {#if t.name}<span translate="no">{t.name}</span>{/if}
    </div>
  {/each}
</div>

<style>
  canvas { position: absolute; z-index: 3; inset: 0; width: 100%; height: 100%; pointer-events: none; }
  .who { position: absolute; z-index: 3; inset: auto 90px 12px; height: 0; pointer-events: none; }
  .tag { position: absolute; bottom: 0; transform: translateX(-50%); display: grid; justify-items: center; gap: 6px; }
  .tag span { max-width: 180px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; padding: 4px 10px; border-radius: 12px; background: rgba(16, 14, 18, 0.82); color: #fff; font-size: 13px; font-weight: 600; }
</style>
