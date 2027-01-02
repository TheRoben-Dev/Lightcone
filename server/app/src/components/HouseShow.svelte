<script lang="ts">
  // Over the film in a watch party: everything people throw.
  import { House } from '../lib/house';
  import { room } from '../lib/party.svelte';
  let canvas: HTMLCanvasElement;
  $effect(() => {
    const house = new House(canvas);
    const hear: typeof room.thrown = (kind, name, seed, big) => house.add(kind, name, seed, big);
    room.thrown = hear;
    return () => {
      house.stop();
      if (room.thrown === hear) room.thrown = null;
    };
  });
</script>

<canvas bind:this={canvas} aria-hidden="true"></canvas>

<style>
  canvas { position: absolute; z-index: 3; inset: 0; width: 100%; height: 100%; pointer-events: none; }
</style>
