<script lang="ts">
  // The Ticket box (desktop TicketBoxPage): every finished movie as a stub, newest first, flipped
  // through by swiping. Tap a stub for the film's page.
  import { appear, fold } from '../lib/motion';
  import type { Ticket } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { app, itemPath } from '../lib/store.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import TicketStub from '../components/TicketStub.svelte';
  import Icon from '../components/Icon.svelte';

  let tickets = $state.raw<Ticket[] | null>(peek<Ticket[]>(paths.tickets) ?? null);
  let at = $state(0);
  let strip: HTMLDivElement;

  $effect(() => {
    fresh<Ticket[]>(paths.tickets).then((r) => { if (r) tickets = r.data; }).catch(() => { tickets ??= []; });
  });

  function onScroll() {
    const i = Math.round(strip.scrollLeft / strip.clientWidth);
    if (i !== at) {
      at = i;
    }
  }
  function go(d: number) {
    if (!tickets) return;
    const i = Math.max(0, Math.min(tickets.length - 1, at + d));
    strip.scrollTo({ left: i * strip.clientWidth, behavior: 'smooth' });
  }
  const total = $derived(tickets?.length ?? 0);
  const rated = $derived(tickets?.filter((t) => t.points > 0) ?? []);
  const avg = $derived(rated.length ? rated.reduce((a, t) => a + t.points, 0) / rated.length / 2 : 0);
</script>

<PageHeader title="Ticket box" back="/memories" />
{#if tickets && total === 0}
  <div in:appear class="empty panel">
    <h2 class="label">No stubs yet</h2>
    <p class="dim">Finish a movie, or mark one watched, and its ticket stub lands here, with your rating on it.</p>
  </div>
{:else if tickets}
  <p in:appear class="summary dim">
    {total} {total === 1 ? 'film' : 'films'}{#if rated.length} · average {avg.toFixed(1)} stars{/if}
  </p>
  <div in:appear class="stage">
    <div class="strip" bind:this={strip} onscroll={onScroll}>
      {#each tickets as t (t.itemId + t.number)}
        <div class="slide">
          <button class="open" onclick={() => { app.navigate(itemPath(t.itemId)); }} aria-label="{t.title}: details">
            <TicketStub ticket={t} small={app.size === 'compact'} />
          </button>
        </div>
      {/each}
    </div>
    {#if app.size !== 'compact'}
      <button transition:fold class="nav prev btn round glass" onclick={() => go(-1)} disabled={at === 0} aria-label="Newer"><Icon name="back" /></button>
      <button transition:fold class="nav next btn round glass" onclick={() => go(1)} disabled={at >= total - 1} aria-label="Older"><Icon name="forward" /></button>
    {/if}
  </div>
  <p in:appear class="count dim">{at + 1} / {total}</p>
{/if}

<style>
  .summary {
    margin: -4px var(--gutter) 10px;
  }
  .stage {
    position: relative;
  }
  .strip {
    display: flex;
    overflow-x: auto;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
    -webkit-overflow-scrolling: touch;
  }
  .strip::-webkit-scrollbar {
    display: none;
  }
  .slide {
    flex: 0 0 100%;
    scroll-snap-align: center;
    display: grid;
    place-items: center;
    padding: 24px var(--gutter) 40px;
  }
  .open {
    width: min(760px, 100%);
    display: grid;
    place-items: center;
    transition: transform 0.25s var(--ease);
  }
  .open:active {
    transform: scale(0.98);
  }
  .nav {
    position: absolute;
    top: 50%;
    translate: 0 -50%;
  }
  .nav:disabled {
    opacity: 0.25;
  }
  .prev { left: 8px; }
  .next { right: 8px; }
  .count {
    text-align: center;
    margin: 0;
    font-variant-numeric: tabular-nums;
  }
  .empty {
    margin: 20px var(--gutter);
    padding: 26px;
    text-align: center;
  }
</style>
