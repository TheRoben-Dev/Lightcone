<script lang="ts">
  // The top of a post: who, when, and about what.
  import { ago } from '../lib/clips.svelte';
  import { openPerson, type By } from '../lib/social.svelte';
  import type { Snippet } from 'svelte';
  import Avatar from './Avatar.svelte';

  let { by, at, about, end }: { by: By; at: string; about?: Snippet; end?: Snippet } = $props();
</script>

<header>
  <button class="face" onclick={() => openPerson(by)} disabled={!by.username} tabindex="-1" aria-hidden="true"><Avatar account={by} size={40} /></button>
  <div class="who">
    <button class="name" onclick={() => openPerson(by)} disabled={!by.username} translate="no">{by.name}</button>
    <span class="dim sub"><span>{ago(at)}</span>{#if about}<span class="dot" aria-hidden="true">·</span>{@render about()}{/if}</span>
  </div>
  {@render end?.()}
</header>

<style>
  header { display: flex; align-items: center; gap: 12px; padding: 12px 14px; }
  .face { flex: none; }
  .who { flex: 1; min-width: 0; display: grid; gap: 1px; justify-items: start; }
  .name { position: relative; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 700; font-size: 15.5px; }
  @media (hover: hover) { .name:not(:disabled):hover { text-decoration: underline; text-underline-offset: 3px; } }
  .sub { font-size: 13.5px; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .dot { margin: 0 5px; }
</style>
