<script lang="ts">
  // One to five stars: a quiet read-only line, or buttons to rate with.
  let { value, size = 14, onrate }: { value: number; size?: number; onrate?: (n: number) => void } = $props();
  let hover = $state(0);
  const shown = $derived(hover || value);
  const d = 'M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.4l-5.9 3.2 1.3-6.6-4.9-4.6 6.6-.8z';
</script>

{#if onrate}
  <div class="stars" role="radiogroup" aria-label="Rating" tabindex="-1" onpointerleave={() => (hover = 0)} style="--s: {size}px">
    {#each [1, 2, 3, 4, 5] as n}
      <button class:on={n <= shown} role="radio" aria-checked={n === value} aria-label="{n} star{n > 1 ? 's' : ''}"
        onpointerenter={(e) => { if (e.pointerType === 'mouse') hover = n; }} onclick={() => { hover = 0; onrate(n); }}>
        <svg viewBox="0 0 24 24"><path {d} /></svg>
      </button>
    {/each}
  </div>
{:else}
  <span class="stars" role="img" aria-label="{value} of 5 stars" style="--s: {size}px">
    {#each [1, 2, 3, 4, 5] as n}<svg viewBox="0 0 24 24" class:on={n <= value}><path {d} /></svg>{/each}
  </span>
{/if}

<style>
  .stars { display: inline-flex; gap: 2px; align-items: center; }
  svg { width: var(--s); height: var(--s); display: block; fill: rgba(var(--dim-rgb), 0.35); transition: fill 0.2s, transform 0.25s var(--ease); }
  svg.on, .on svg { fill: var(--accent); }
  button { min-width: 44px; min-height: 44px; display: grid; place-items: center; border-radius: 50%; }
  button:active svg { transform: scale(0.86); }
</style>
