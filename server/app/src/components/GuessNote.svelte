<script lang="ts">
  // Beside the stars, before you give them: friends who guessed your rating are going to see it. Or not.
  import { guessApi } from '../lib/guesses';
  import { fold } from '../lib/motion';
  import type { By } from '../lib/social.svelte';
  import { app } from '../lib/store.svelte';

  let { id }: { id: string } = $props();
  let all = $state.raw<{ id: string; by: By }[]>([]);
  let busy = $state(false);
  $effect(() => {
    const about = id;
    guessApi.waiting(about).then((w) => { if (about === id) all = w; }).catch(() => {});
  });
  const names = $derived(all.length > 2 ? `${all[0].by.name} and ${all.length - 1} others` : all.map((x) => x.by.name).join(' and '));
  async function keep() {
    busy = true;
    try {
      for (const x of all) await guessApi.pass(x.id);
      all = [];
      app.notify('They won’t see your rating through their guess', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

{#if all.length}
  <div transition:fold class="note">
    <span><b translate="no">{names}</b> guessed your rating. Rate it, and you’ll both see how close it was, shared or not.</span>
    <button class="btn ghost" disabled={busy} onclick={keep}>Keep mine to myself</button>
  </div>
{/if}

<style>
  .note { display: flex; flex-wrap: wrap; align-items: center; justify-content: center; gap: 4px 12px; max-width: 560px; font-size: 14.5px; line-height: 1.4; text-align: center; }
  .btn { min-height: 44px; padding: 0 12px; font-size: 14px; }
</style>
