<script lang="ts">
  // A poster, still or cover. With no artwork it draws the desktop's generated card: the item's own
  // colour, a projector-beam sweep and the title. Watched tick, unwatched count, watchlist ribbon
  // and a progress line along the bottom. A category (genre, decade...) shows a few of its titles.
  import CaseBundle from './CaseBundle.svelte';
  import type { Item } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import { longpress } from '../lib/gestures';
  import { menu } from '../lib/menu.svelte';

  let {
    item,
    wide = false,
    showTitle = true,
    onpress,
    note,
    flag,
  }: { item: Item; wide?: boolean; showTitle?: boolean; onpress?: () => void; /** The line under the title, when it isn't the year. */ note?: string; /** A word on the art ("Airing"). */ flag?: string } = $props();

  let loaded = $state(false);
  let failed = $state(false);
  /** Seen before: it shows at once instead of fading in again. */
  let ready = $state(false);
  function already(img: HTMLImageElement) {
    if (img.complete && img.naturalWidth) ready = loaded = true;
  }
  const color = $derived(tileColor(item.title, app.theme));
  const bundle = $derived(!wide && item.covers && item.covers.length > 1 ? item.covers : null);
  const progress = $derived(item.position && item.duration ? Math.min(1, item.position / item.duration) : 0);
  const caption = $derived(
    item.kind === 'episode'
      ? (item.parentTitle ?? item.title)
      : item.title,
  );
  const sub = $derived(
    note !== undefined ? note : item.kind === 'episode'
      ? `${item.season != null ? `S${item.season} · ` : ''}E${item.index ?? '?'}${item.title ? ' · ' + item.title : ''}`
      : (item.year ? String(item.year) : item.subtitle ?? ''),
  );

  function open() {
    if (onpress) onpress();
    else app.navigate(itemPath(item.id));
  }
</script>

<button
  class="tile"
  class:wide
  class:bundle
  style="--tile: {color}"
  onclick={open}
  use:longpress={() => menu.open(item)}
  aria-label={item.title}
  data-raw
>
  <div class="art chamfer">
    {#if bundle}
      <CaseBundle covers={bundle} />
    {:else if item.poster && !failed}
      <img src={item.poster} alt="" loading="lazy" decoding="async" class:loaded class:ready use:already onload={() => (loaded = true)} onerror={() => (failed = true)} />
    {/if}
    {#if !bundle && (!item.poster || failed || !loaded)}
      <div class="gen" class:hide={loaded && !failed}>
        {#if !item.poster || failed}
          <div class="beam"></div>
          <span class="gen-title label">{item.kind === 'episode' ? item.parentTitle ?? item.title : item.title}</span>
        {/if}
      </div>
    {/if}
    {#if item.onWatchlist}
      <span class="ribbon" aria-label="On watchlist"></span>
    {/if}
    {#if item.watched && item.kind !== 'show'}
      <span class="badge tick" aria-label="Watched">✓</span>
    {:else if item.unwatched}
      <span class="badge">{item.unwatched}</span>
    {/if}
    {#if flag}<span class="flag">{flag}</span>{/if}
    {#if item.request === 'open'}
      <span class="asked">Requested</span>
    {/if}
    {#if progress > 0.01 && !item.watched}
      <span class="progress"><span style="width: {progress * 100}%"></span></span>
    {/if}
  </div>
  {#if showTitle}
    <span class="cap label">{caption}</span>
    {#if sub}<span class="sub">{sub}</span>{/if}
  {/if}
</button>

<style>
  .tile {
    display: flex;
    flex-direction: column;
    gap: 6px;
    width: 100%;
    text-align: left;
    transition: transform 0.25s var(--ease);
  }
  .tile:active {
    transform: scale(0.975);
  }
  /* With a mouse: a thin frame around the art, and nothing moves. */
  @media (hover: hover) {
    .art::after {
      content: '';
      position: absolute;
      inset: 0;
      border-radius: inherit;
      box-shadow: inset 0 0 0 2px color-mix(in srgb, var(--text) 80%, transparent);
      opacity: 0;
      transition: opacity 0.15s;
      pointer-events: none;
    }
    .tile:hover .art::after { opacity: 1; }
    .tile:hover .cap { color: var(--bright); }
  }
  :global(.tile.pressed-long) {
    transform: scale(1.03) !important;
  }
  .art {
    position: relative;
    width: 100%;
    aspect-ratio: 2 / 3;
    border-radius: var(--radius);
    overflow: hidden;
    background: var(--tile);
    border: var(--hairline) solid var(--line);
    box-shadow: 0 var(--bevel) 0 rgba(0, 0, 0, 0.5), 0 10px 24px -14px rgba(0, 0, 0, 0.8);
  }
  /* A category: only its cases, no card. Beside ordinary posters it stands on the same line. */
  .bundle { height: 100%; justify-content: flex-end; }
  .bundle .art {
    aspect-ratio: auto;
    overflow: visible;
    clip-path: none;
    border: 0;
    border-radius: 0;
    background: none;
    box-shadow: none;
  }
  .bundle .art::after { display: none; }
  .wide .art {
    aspect-ratio: 16 / 9;
  }
  img {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: cover;
    opacity: 0;
    transition: opacity 0.25s;
  }
  img.loaded {
    opacity: 1;
  }
  img.ready {
    transition: none;
  }
  .gen {
    position: absolute;
    inset: 0;
    background: radial-gradient(120% 90% at 20% 0%, color-mix(in srgb, var(--tile) 70%, white 18%), var(--tile) 55%, color-mix(in srgb, var(--tile) 70%, black) 100%);
    transition: opacity 0.4s;
    display: flex;
    align-items: flex-end;
    padding: 12px;
  }
  .gen.hide {
    opacity: 0;
  }
  .beam {
    position: absolute;
    inset: -20%;
    background: linear-gradient(115deg, transparent 35%, rgba(255, 240, 210, 0.16) 48%, transparent 60%);
  }
  .gen-title {
    position: relative;
    color: #fff;
    font-weight: 700;
    font-size: 15px;
    line-height: 1.15;
    text-shadow: 0 1px 8px rgba(0, 0, 0, 0.5);
    display: -webkit-box;
    -webkit-line-clamp: 4;
    line-clamp: 4;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
  .wide .gen-title {
    font-size: 14px;
  }
  .ribbon {
    position: absolute;
    top: 0;
    left: 10px;
    width: 14px;
    height: 20px;
    background: var(--accent);
    clip-path: polygon(0 0, 100% 0, 100% 100%, 50% 75%, 0 100%);
    filter: drop-shadow(0 2px 3px rgba(0, 0, 0, 0.5));
  }
  .badge {
    position: absolute;
    top: 7px;
    right: 7px;
    min-width: 22px;
    height: 22px;
    padding: 0 6px;
    border-radius: 11px;
    background: rgba(10, 8, 10, 0.78);
    color: #fff;
    font-size: 12px;
    font-weight: 700;
    display: grid;
    place-items: center;
  }
  .asked {
    position: absolute;
    left: 0;
    right: 0;
    bottom: 0;
    padding: 14px 8px 7px;
    background: linear-gradient(to top, rgba(0, 0, 0, 0.82), transparent);
    color: #fff;
    font-size: 12px;
    font-weight: 700;
    text-align: center;
  }
  .flag {
    position: absolute;
    left: 7px;
    bottom: 7px;
    padding: 4px 8px;
    border-radius: 11px;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 12px;
    line-height: 1.15;
    font-weight: 700;
  }
  .badge.tick {
    background: var(--accent);
  }
  .progress {
    position: absolute;
    left: 8px;
    right: 8px;
    bottom: 8px;
    height: 4px;
    border-radius: 2px;
    background: rgba(255, 255, 255, 0.25);
    overflow: hidden;
  }
  .progress span {
    display: block;
    height: 100%;
    background: var(--accent);
    border-radius: 2px;
  }
  .cap {
    font-size: 14px;
    font-weight: 600;
    line-height: 1.2;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    padding: 0 2px;
  }
  .sub {
    margin-top: -4px;
    font-size: 12.5px;
    color: var(--dim);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    padding: 0 2px;
  }
</style>
