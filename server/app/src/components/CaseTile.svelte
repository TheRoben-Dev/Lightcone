<script lang="ts">
  // An anime season or genre: its titles as DVD cases, the front one with a Japanese paper strip.
  import CaseBundle from './CaseBundle.svelte';

  let { covers, strip, label, count, onpress }: { covers: string[]; strip: string; label: string; count: number; onpress: () => void } = $props();
</script>

<button class="tile" onclick={onpress} aria-label={label}>
  <div data-tilt><CaseBundle {covers} label={strip} /></div>
  <span class="cap label">{label}</span>
  <span class="sub">{count === 1 ? '1 title' : `${count} titles`}</span>
</button>

<style>
  .tile { display: flex; flex-direction: column; justify-content: flex-end; gap: 6px; width: 100%; height: 100%; text-align: left; transition: transform 0.25s var(--ease); }
  .tile:active { transform: scale(0.975); }
  .cap { padding: 0 2px; font-size: 14px; font-weight: 600; line-height: 1.2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub { margin-top: -4px; padding: 0 2px; font-size: 12.5px; color: var(--dim); }
  @media (hover: hover) { .tile:hover .cap { color: var(--bright); } }
</style>
