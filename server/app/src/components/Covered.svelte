<script lang="ts">
  // Words that give something away: blurred until they are tapped. Whoever wrote them or has watched the title never gets here covered.
  import type { Snippet } from 'svelte';
  import { social } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { review, children }: { review: { id: string; cover: boolean }; children: Snippet } = $props();
  const on = $derived(social.covered(review));
</script>

<div class="cover" class:on>
  <div class="in" inert={on} aria-hidden={on}>{@render children()}</div>
  {#if on}<button transition:fold class="tap" onclick={() => social.uncover(review.id)}><span class="pill"><Icon name="eye" size={17} /><span>Spoilers. Tap to read</span></span></button>{/if}
</div>

<style>
  .cover { position: relative; width: 100%; min-width: 0; }
  .in { transition: filter 0.35s var(--ease), opacity 0.35s; }
  .on { min-height: 64px; }
  .on .in { filter: blur(8px); opacity: 0.55; user-select: none; -webkit-user-select: none; max-height: 150px; overflow: hidden; }
  .tap { position: absolute; inset: -4px; display: grid; place-items: center; width: auto; }
  .pill { display: inline-flex; align-items: center; gap: 8px; min-height: 38px; padding: 0 15px; border-radius: 999px; font-size: 14px; font-weight: 650; color: #fff; background: rgba(12, 9, 14, 0.72); box-shadow: 0 6px 18px -6px rgba(0, 0, 0, 0.6); transition: background-color 0.2s, scale 0.2s var(--ease); }
  @media (hover: hover) { .tap:hover .pill { background: rgba(12, 9, 14, 0.9); scale: 1.03; } }
  .tap:active .pill { scale: 0.96; }
</style>
