<script lang="ts">
  // The film up front on Home: the poster blown up into a soft backdrop with the
  // sharp poster, title and a Play button over it.
  import { appear, fold } from '../lib/motion';
  import Cover from './Cover.svelte';
  import type { Item } from '../lib/api';
  import Icon from './Icon.svelte';
  import { openItem, play } from '../lib/actions';
  import { app } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import { fmtTime } from '../lib/api';
  import { menu } from '../lib/menu.svelte';

  let { item, resume = false }: { item: Item; resume?: boolean } = $props();
  const title = $derived(item.kind === 'episode' ? (item.parentTitle ?? item.title) : item.title);
  const meta = $derived(
    item.kind === 'episode'
      ? `S${item.season ?? '?'} · E${item.index ?? '?'} · ${item.title}`
      : [item.year, item.genres?.slice(0, 2).join(', '), item.durationText].filter(Boolean).join(' · '),
  );
  const details = () => openItem(item);
  const left = $derived(item.position && item.duration ? item.duration - item.position : 0);
</script>

<section class="hero chamfer" style="--tile: {tileColor(title, app.theme)}">
  {#if item.poster}
    {#key item.poster}
      <div in:appear class="back"><Cover src={item.poster} /></div>
    {/key}
  {/if}
  <div class="shade"></div>
  <div class="content">
    {#if item.poster}
      <button transition:fold class="poster chamfer" onclick={details} tabindex="-1" aria-hidden="true" data-raw><Cover src={item.poster} /></button>
    {/if}
    <div class="text">
      <span class="kicker label">{resume ? 'Continue watching' : 'Recently added'}</span>
      <h2 class="label" translate="no"><button onclick={details}>{title}</button></h2>
      <p class="meta dim">{meta}</p>
      {#if item.overview && app.size !== 'compact'}<p transition:fold class="ov" translate="no">{item.overview}</p>{/if}
      {#if app.size !== 'compact'}{@render buttons()}{/if}
    </div>
    {#if app.size === 'compact'}{@render buttons()}{/if}
  </div>
</section>

{#snippet buttons()}
      <div class="buttons">
        {#if item.playable}
          <button transition:fold class="btn primary" onclick={() => play(item)}>
            <Icon name="play" size={18} />{resume && left > 0 ? `Resume · ${fmtTime(left)} left` : 'Play'}
          </button>
        {/if}
        <button class="btn" onclick={details}><Icon name="info" size={18} />Details</button>
        {#if resume}<button transition:fold class="btn round" onclick={() => menu.open(item)} aria-label="More" title="More" aria-haspopup="dialog"><Icon name="more" size={18} stroke={3} /></button>{/if}
      </div>
{/snippet}

<style>
  .hero {
    position: relative;
    margin: 0 var(--gutter) 28px;
    min-height: clamp(280px, 42vh, 420px);
    border-radius: var(--radius-lg);
    overflow: hidden;
    background: radial-gradient(120% 120% at 70% 0%, color-mix(in srgb, var(--tile) 80%, white 10%), var(--tile) 50%, var(--bg));
    border: var(--hairline) solid var(--line);
    box-shadow: 0 30px 60px -30px rgba(0, 0, 0, 0.8), 0 var(--bevel) 0 rgba(0, 0, 0, 0.5);
    display: flex;
    align-items: flex-end;
    isolation: isolate;
  }
  .back {
    position: absolute;
    inset: -12%;
    filter: blur(28px) saturate(1.35) brightness(0.75);
    transform: scale(1.1);
    z-index: -2;
  }
  .back :global(img) {
    object-position: center 30%;
  }
  .shade {
    position: absolute;
    inset: 0;
    z-index: -1;
    background:
      linear-gradient(to top, color-mix(in srgb, var(--bg) 92%, transparent) 0%, transparent 70%),
      linear-gradient(to right, color-mix(in srgb, var(--bg) 60%, transparent), transparent 70%);
  }
  .content {
    display: flex;
    align-items: flex-end;
    gap: 26px;
    padding: clamp(18px, 3vw, 34px);
    width: 100%;
  }
  .poster {
    width: clamp(130px, 16vw, 190px);
    flex: none;
    aspect-ratio: 2/3;
    overflow: hidden;
    border-radius: var(--radius);
    box-shadow: 0 24px 50px -16px rgba(0, 0, 0, 0.9);
  }
  .text {
    flex: 1;
    min-width: 0;
  }
  .kicker {
    font-size: 12px;
    font-weight: 700;
    letter-spacing: 0.14em;
    text-transform: uppercase;
    color: var(--accent-text);
  }
  h2 {
    margin: 6px 0 6px;
    font-size: clamp(28px, 4.6vw, 48px);
    line-height: 1.02;
    font-weight: 800;
    text-shadow: 0 2px 24px rgba(0, 0, 0, 0.45);
  }
  h2 button { font: inherit; letter-spacing: inherit; text-transform: inherit; text-align: left; color: inherit; text-shadow: inherit; }
  .meta {
    margin: 0 0 10px;
    font-size: 14.5px;
  }
  .ov {
    margin: 0 0 16px;
    max-width: 60ch;
    line-height: 1.45;
    font-size: 15px;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
    color: color-mix(in srgb, var(--text) 85%, transparent);
  }
  .buttons {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
  }
  /* Phones: the picture beside the title, the buttons under both. */
  @media (max-width: 599.9px) {
    .hero { min-height: 0; }
    .content { flex-wrap: wrap; align-items: center; gap: 16px; padding: 16px; }
    .poster { width: 112px; }
    h2 { font-size: 26px; line-height: 1.08; overflow-wrap: anywhere; }
    .meta { margin: 0; line-height: 1.4; }
    .buttons { flex: 1 0 100%; }
    .buttons :global(.btn) { flex: 1 1 auto; padding-inline: 12px; white-space: nowrap; }
  }
</style>
