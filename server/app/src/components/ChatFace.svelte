<script lang="ts">
  // Who a chat is with: a person's picture, or for a group two of its people.
  import { app } from '../lib/store.svelte';
  import type { With } from '../lib/messages.svelte';
  import { online } from '../lib/online.svelte';
  import Avatar from './Avatar.svelte';
  import OnlineDot from './OnlineDot.svelte';
  let { chat, size = 46, status = false }: { chat: With; size?: number; /** With whether they're online. */ status?: boolean } = $props();
  const two = $derived.by(() => {
    const all = chat.group?.people ?? [], others = all.filter((p) => p.id !== app.account?.id);
    return (others.length ? others : all).slice(0, 2);
  });
</script>

{#snippet face()}{#if chat.group}
  <span class="two" class:one={two.length < 2} style="--s: {size}px">{#each two as p (p.id)}<span><Avatar account={p} size={Math.round(size * (two.length < 2 ? 1 : 0.68))} /></span>{/each}</span>
{:else}<Avatar account={chat} {size} />{/if}{/snippet}

{#if status}<OnlineDot on={online.chat(chat)} {size}>{@render face()}</OnlineDot>{:else}{@render face()}{/if}

<style>
  .two { flex: none; position: relative; display: block; width: var(--s); height: var(--s); }
  .two > span { position: absolute; top: 0; left: 0; display: block; line-height: 0; }
  /* The one in front has an edge, so two alike colours stay two. */
  .two:not(.one) > span:last-child { top: auto; left: auto; right: 0; bottom: 0; border-radius: calc(var(--s) * 0.24); box-shadow: 0 0 0 2px var(--panel); }
</style>
