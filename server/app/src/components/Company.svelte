<script lang="ts">
  // Over your film: a friend asks to watch along. A yes turns it into a watch party from where it is.
  import { live } from '../lib/live';
  import { growIn, shrinkOut } from '../lib/motion';
  import { watching } from '../lib/watching.svelte';
  import Avatar from './Avatar.svelte';

  const a = $derived(watching.asks[0]);
  $effect(() => {
    const look = () => void watching.lookAsks();
    const off = live.on('company', look), stop = live.keepLooking(look, 15000);
    return () => { off(); stop(); };
  });
</script>

{#if a}
  {#key a.id}
    <div class="company upnext" in:growIn={{ from: 0.92 }} out:shrinkOut role="status">
      <Avatar account={a.who} size={42} />
      <span class="t"><b translate="no">{a.who.name}</b><span>wants to watch with you</span></span>
      <span class="b">
        <button class="btn primary" disabled={watching.busy} onclick={() => watching.answer(a, true)}>Let them in</button>
        <button class="btn ghost" disabled={watching.busy} onclick={() => watching.answer(a, false)}>Not now</button>
      </span>
    </div>
  {/key}
{/if}

<style>
  .company { position: absolute; z-index: 30; top: calc(70px + var(--safe-top)); right: calc(18px + var(--safe-right)); display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; max-width: min(480px, calc(100% - 36px)); padding: 12px 14px; border: 1px solid rgba(255, 255, 255, 0.14); border-radius: var(--radius-lg); background: rgba(16, 16, 20, 0.9); color: #fff; box-shadow: 0 18px 50px rgba(0, 0, 0, 0.55); pointer-events: auto; }
  .t { flex: 1 1 160px; min-width: 0; display: grid; gap: 1px; font-size: 14px; }
  .t b { font-size: 15.5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .t span { opacity: 0.8; }
  .b { display: flex; gap: 4px; }
</style>
