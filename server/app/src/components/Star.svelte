<script lang="ts">
  // One star: empty, half or full. The colours come from --star-off and --star-on around it.
  let { fill }: { fill: 0 | 1 | 2 } = $props();
  const d = 'M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.4l-5.9 3.2 1.3-6.6-4.9-4.6 6.6-.8z';
</script>

<svg viewBox="0 0 24 24" class:on={fill > 0} aria-hidden="true"><path class="off" {d} /><path class="lit" class:half={fill === 1} {d} /></svg>

<style>
  svg { display: block; width: var(--s, 14px); height: var(--s, 14px); transition: transform 0.25s var(--ease), filter 0.3s; }
  .off { fill: var(--star-off, rgba(var(--dim-rgb), 0.35)); }
  .lit { fill: var(--star-on, var(--accent)); opacity: 0; transition: opacity 0.2s; }
  .on .lit { opacity: 1; }
  .half { clip-path: inset(0 50% 0 0); }
</style>
