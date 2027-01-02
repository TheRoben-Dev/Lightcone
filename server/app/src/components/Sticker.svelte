<script lang="ts">
  // An award as a die-cut sticker, put down by hand: never quite straight.
  import AwardArt from './AwardArt.svelte';
  let { kind, seed, size = 60 }: { kind: string; seed: string; size?: number } = $props();
  const n = $derived([...seed].reduce((h, c) => ((h * 31 + c.charCodeAt(0)) >>> 0) % 9973, 7));
  const lean = $derived(((n % 27) - 13) * 1.15);
</script>

<span class="sticker" style="--lean: {lean}deg; --lift: {(n % 7) - 3}px; --e: {Math.max(1.6, size / 30)}px"><AwardArt {kind} {size} /></span>

<style>
  .sticker {
    display: inline-block;
    rotate: var(--lean);
    translate: 0 var(--lift);
    filter: drop-shadow(var(--e) 0 0.3px #f6f1e6) drop-shadow(calc(var(--e) * -1) 0 0.3px #f6f1e6) drop-shadow(0 var(--e) 0.3px #f6f1e6) drop-shadow(0 calc(var(--e) * -1) 0.3px #f6f1e6) drop-shadow(1px 4px 4px rgba(0, 0, 0, 0.5));
    transition: rotate 0.35s var(--ease), scale 0.35s var(--ease);
  }
  @media (hover: hover) { .sticker:hover { rotate: 0deg; scale: 1.08; } }
</style>
