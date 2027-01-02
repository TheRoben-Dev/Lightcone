<script lang="ts">
  // One season of a show: seen or not, back to the start, and what you made of it.
  import type { Item, Season } from '../lib/api';
  import { markWatched, resetProgress, writeReview } from '../lib/actions';
  import { fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { show, season, title }: { show: Item; season: Season; /** The show's, as its page names it. */ title: string } = $props();
  let open = $state(false);
  const eps = $derived(season.episodes.filter((e) => e.playable));
  const seen = $derived(eps.length > 0 && eps.every((e) => e.watched));
  const started = $derived(eps.some((e) => e.watched || e.position));
  function run(f: () => unknown) {
    open = false;
    f();
  }
</script>

<button class="btn ghost round" onclick={() => (open = true)} aria-label="Season options" title="Season options" aria-haspopup="dialog"><Icon name="more" stroke={3} /></button>

<Sheet raw {open} onclose={() => (open = false)} title="{title} · {season.title}">
  <div class="list">
    {#if !seen}<button transition:fold class="row" onclick={() => run(() => markWatched(show, true, season))}><Icon name="check" /><span>Mark season watched</span></button>{/if}
    {#if seen}<button transition:fold class="row" onclick={() => run(() => markWatched(show, false, season))}><Icon name="eye" /><span>Mark season unwatched</span></button>
    {:else if started}<button transition:fold class="row" onclick={() => run(() => resetProgress(show, season))}><Icon name="replay" /><span>Reset progress</span></button>{/if}
    {#if (season.number ?? 0) > 0 && !tv.on}<button transition:fold class="row" onclick={() => run(() => writeReview(show, null, { number: season.number!, title: season.title }))}><Icon name="star" /><span>Review this season</span></button>{/if}
  </div>
</Sheet>

<style>
  .btn { flex: none; }
  .list { display: grid; gap: 2px; padding-bottom: 6px; }
  .row { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 12px; border-radius: var(--radius); font-size: 16px; font-weight: 500; text-align: left; }
  .row :global(svg) { color: var(--accent-text); }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.07); } }
</style>
