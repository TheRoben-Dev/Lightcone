<script lang="ts">
  // Around a picture: a green dot for online, a grey ring for offline, nothing when that isn't yours to know.
  import type { Snippet } from 'svelte';
  let { on, size, children }: { on?: boolean; /** Of the picture. */ size: number; children: Snippet } = $props();
</script>

<span class="face" style="--d: {Math.max(11, Math.round(size * 0.3))}px">{@render children()}{#if on !== undefined}<span class="dot" class:on role="img" aria-label={on ? 'Online' : 'Offline'} title={on ? 'Online' : 'Offline'}></span>{/if}</span>

<style>
  .face { flex: none; position: relative; display: block; line-height: 0; }
  /* The edge is the panel's own colour, so it reads on any picture. */
  .dot { position: absolute; right: -3px; bottom: -3px; width: var(--d); height: var(--d); box-sizing: content-box; border: 2px solid var(--panel); border-radius: 50%; background: var(--panel); box-shadow: inset 0 0 0 2.5px var(--dim); transition: background 0.25s, box-shadow 0.25s; }
  .on { background: #3ecf6e; box-shadow: inset 0 0 0 2.5px #3ecf6e; }
</style>
