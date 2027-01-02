<script lang="ts">
  // Comments friends left at this moment of the film.
  import { marks } from '../lib/marks.svelte';
  import { fadeOut, growIn } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  let { high = false }: { /** The controls are up: stay above them. */ high?: boolean } = $props();
</script>

<div class="bubbles" class:high aria-live="polite">
  {#each marks.said as m (m.id)}
    <div class="b" in:growIn={{ from: 0.94, duration: 240 }} out:fadeOut>
      <Avatar account={m.by} size={28} />
      <span><b translate="no">{m.by.name}</b> <span translate="no">{m.text}</span></span>
    </div>
  {/each}
</div>

<style>
  .bubbles { position: absolute; z-index: 5; left: calc(18px + var(--safe-left)); bottom: calc(76px + var(--safe-bottom)); display: grid; gap: 8px; max-width: min(380px, 70vw); pointer-events: none; transition: translate 0.3s var(--ease); }
  .high { translate: 0 -104px; }
  .b { display: flex; align-items: flex-start; gap: 10px; justify-self: start; padding: 8px 14px 8px 8px; border-radius: 16px; background: rgba(20, 20, 20, 0.82); font-size: 14.5px; line-height: 1.4; }
  .b > span { padding-top: 4px; overflow-wrap: anywhere; }
  b { font-weight: 650; }
</style>
