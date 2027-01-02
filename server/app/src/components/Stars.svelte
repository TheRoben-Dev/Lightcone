<script lang="ts">
  // A rating of up to ten points as five stars with halves: a quiet read-only line, or something to rate
  // with. Point, tap or slide over the stars; the left half of a star is the half. With keys and on a TV
  // every half is a button of its own.
  import { fillOf, starsOf } from '../lib/stars';
  import Star from './Star.svelte';

  let { value, size = 14, onrate, onhover, disabled = false }: { value: number; size?: number; onrate?: (points: number) => void; onhover?: (points: number) => void; disabled?: boolean } = $props();
  let hover = $state(0);
  let sliding = false;
  let row = $state<HTMLElement>(null!);
  const shown = $derived(hover || value);
  function point(n: number) {
    if (n === hover) return;
    hover = n;
    onhover?.(n);
  }
  const at = (e: PointerEvent) => {
    const r = row.getBoundingClientRect();
    return Math.max(1, Math.min(10, Math.ceil(((e.clientX - r.left) / r.width) * 10)));
  };
  function down(e: PointerEvent) {
    if (disabled || e.button !== 0) return;
    sliding = true;
    point(at(e));
  }
  function move(e: PointerEvent) {
    if (!disabled && (sliding || e.pointerType === 'mouse')) point(at(e));
  }
  function up(e: PointerEvent) {
    if (!sliding) return;
    const n = at(e);
    stop();
    onrate!(n);
  }
  function stop() {
    sliding = false;
    point(0);
  }
</script>

{#if onrate}
  <div bind:this={row} class="stars rate" role="radiogroup" aria-label="Rating" tabindex="-1" style="--s: {size}px"
    onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={stop} onpointerleave={stop}>
    {#each [1, 2, 3, 4, 5] as n (n)}
      <span class="star"><Star fill={fillOf(shown, n)} />
        {#each [2 * n - 1, 2 * n] as p (p)}
          <!-- A pointer is handled by the row: a click with a detail is its echo. -->
          <button type="button" class="h" role="radio" aria-checked={p === value} aria-label={p === 2 ? '1 star' : `${starsOf(p)} stars`} {disabled} onclick={(e) => { if (!e.detail) onrate(p); }}></button>
        {/each}
      </span>
    {/each}
  </div>
{:else}
  <span class="stars" role="img" aria-label="{starsOf(value)} of 5 stars" style="--s: {size}px">
    {#each [1, 2, 3, 4, 5] as n (n)}<Star fill={fillOf(value, n)} />{/each}
  </span>
{/if}

<style>
  .stars { display: inline-flex; gap: 2px; align-items: center; }
  .rate { gap: 0; cursor: pointer; touch-action: pan-y; user-select: none; -webkit-user-select: none; }
  .star { position: relative; display: grid; place-items: center; min-width: max(44px, calc(var(--s) + 12px)); min-height: max(44px, calc(var(--s) + 12px)); }
  .h { position: absolute; top: 0; bottom: 0; left: 0; width: 50%; border-radius: 8px; }
  .h + .h { left: 50%; }
</style>
