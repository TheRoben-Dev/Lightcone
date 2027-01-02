<script lang="ts">
  // Above the seek bar when you watch on your own: something to throw, or a few words, for this moment.
  import { tick } from 'svelte';
  import { fmtTime } from '../lib/api';
  import type { Throw } from '../lib/house';
  import { marks } from '../lib/marks.svelte';
  import { appear } from '../lib/motion';
  import HouseRow from './HouseRow.svelte';
  import Icon from './Icon.svelte';
  let { onthrow, onlist, place, writing = $bindable(null) }: { onthrow: (k: Throw) => void; onlist: () => void; place: () => number; /** The moment being written about. */ writing?: number | null } = $props();
  let text = $state('');
  let busy = $state(false);
  let box = $state<HTMLInputElement | null>(null);
  // It belongs to the moment the writing began, however long that takes.
  async function write() {
    writing = place();
    await tick();
    box?.focus();
  }
  $effect(() => { if (writing != null) box?.focus(); });
  async function send(e: Event) {
    e.preventDefault();
    if (!text.trim() || busy || writing == null) return;
    busy = true;
    if (await marks.leave('say', writing, text)) { text = ''; writing = null; }
    busy = false;
  }
  function key(e: KeyboardEvent) {
    e.stopPropagation();
    if (e.key === 'Escape') { e.preventDefault(); writing = null; }
  }
</script>

<div class="markbar">
  {#if writing == null}
    <div in:appear class="in">
      <HouseRow onpick={onthrow} smoke={marks.smoke} />
      <button type="button" class="b" onclick={write} aria-label="Leave a comment" title="Leave a comment (T)"><Icon name="comment" size={22} /></button>
      <button type="button" class="b" onclick={onlist} aria-label="What’s been left here" title="What’s been left here"><Icon name="list" size={21} /></button>
    </div>
  {:else}
    <form in:appear class="in" onsubmit={send}>
      <!-- Typing is not for the player's keys. -->
      <input bind:this={box} bind:value={text} maxlength="200" placeholder="Say something at {fmtTime(writing)}" aria-label="Leave a comment" enterkeyhint="send" onkeydown={key} />
      <button type="button" class="b" onclick={() => (writing = null)} aria-label="Cancel"><Icon name="x" size={18} /></button>
      <button class="b" disabled={!text.trim() || busy} aria-label="Send"><Icon name="send" size={19} /></button>
    </form>
  {/if}
</div>

<style>
  .markbar { align-self: flex-end; margin-bottom: 4px; padding: 3px 6px; border-radius: 999px; background: rgba(20, 20, 20, 0.72); }
  .in { display: flex; align-items: center; width: min(420px, calc(100vw - 50px)); min-height: 42px; }
  .in :global(.row) { flex: 1; min-width: 0; }
  .b { flex: 0 1 42px; display: grid; place-items: center; min-width: 34px; height: 42px; border-radius: 12px; transition: opacity 0.2s; }
  .b:disabled { opacity: 0.35; }
  input { flex: 1; min-width: 0; height: 40px; padding: 0 12px; border: 0; background: none; color: inherit; font: inherit; font-size: 16px; outline: none; }
  input::placeholder { color: rgba(255, 255, 255, 0.62); }
</style>
