<script lang="ts">
  // Everyone's clips as a feed. Only the post nearest the middle of the screen has a player at all, so a
  // long feed costs no more than its pictures.
  import { app } from '../lib/store.svelte';
  import { clipView as v, type Clip } from '../lib/clips.svelte';
  import { flow, still } from '../lib/motion';
  import ClipComments from './ClipComments.svelte';
  import ClipPost from './ClipPost.svelte';
  import Sheet from './Sheet.svelte';

  let { clips }: { clips: Clip[] } = $props();
  let feed = $state<HTMLElement | null>(null);
  let current = $state('');
  let talk = $state('');
  const about = $derived(talk ? v.all?.find((c) => c.id === talk) ?? null : null);

  let wait = 0;
  function look() {
    clearTimeout(wait);
    wait = window.setTimeout(() => {
      if (!feed || !v.autoplay || still() || document.hidden) return void (current = '');
      const mid = innerHeight * 0.48;
      let best = '', near = Infinity;
      for (const p of feed.querySelectorAll<HTMLElement>('[data-clip] .media')) {
        const b = p.getBoundingClientRect();
        if (b.bottom < innerHeight * 0.15 || b.top > innerHeight * 0.85) continue;
        const d = Math.abs((b.top + b.bottom) / 2 - mid);
        if (d < near) { near = d; best = p.closest<HTMLElement>('[data-clip]')!.dataset.clip!; }
      }
      current = best;
    }, 140);
  }
  $effect(() => {
    void clips.length;
    void v.autoplay;
    look();
    return () => clearTimeout(wait);
  });
</script>

<svelte:window onscroll={look} onresize={look} />
<svelte:document onvisibilitychange={look} />

<div class="feed" bind:this={feed} use:flow>
  {#each clips as c (c.id)}<ClipPost clip={c} playing={c.id === current && !talk && !app.switching} oncomments={() => (talk = c.id)} />{/each}
</div>

<Sheet open={!!about} onclose={() => (talk = '')} title="Comments" wide>
  {#if about}<div class="talk"><ClipComments clip={about} /></div>{/if}
</Sheet>

<style>
  .feed { display: grid; gap: 18px; max-width: 680px; margin: 0 auto; padding: 4px var(--gutter) 30px; }
  .talk { min-height: 40vh; }
  @media (max-width: 599px) { .feed { padding: 0 10px 24px; gap: 14px; } .talk { min-height: 58vh; } }
</style>
