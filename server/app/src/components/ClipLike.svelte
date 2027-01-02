<script lang="ts">
  // The heart under a clip or a review. It answers at once and puts itself right if the server says otherwise.
  import { app } from '../lib/store.svelte';
  import type { Clip } from '../lib/clips.svelte';
  import { talk, type Review, type Scene } from '../lib/social.svelte';
  import { still } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { clip, onchange }: { clip: Clip | Review | Scene; onchange?: (c: never) => void } = $props();
  let heart = $state<HTMLElement | null>(null);
  const put = (c: Clip | Review | Scene) => { talk.put(c); onchange?.(c as never); };

  async function flip() {
    const was = clip, on = !clip.liked;
    put({ ...clip, liked: on, likes: clip.likes + (on ? 1 : -1) });
    if (on && !still()) heart?.animate([{ scale: 1 }, { scale: 1.35, offset: 0.35 }, { scale: 0.92, offset: 0.7 }, { scale: 1 }], { duration: 420, easing: 'ease-out' });
    try {
      put(await talk.like(was, on));
    } catch (e) {
      put(was);
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<button class="btn ghost" class:on={clip.liked} aria-pressed={clip.liked} aria-label="Like" onclick={flip}>
  <span class="h" bind:this={heart}><Icon name={clip.liked ? 'heart-fill' : 'heart'} size={22} /></span><span class="n">{clip.likes || ''}</span>
</button>

<style>
  .btn { padding: 0 10px; gap: 7px; }
  .h { display: grid; }
  .on { color: var(--accent-text); }
  .n { font-variant-numeric: tabular-nums; min-width: 1ch; text-align: left; }
</style>
