<script lang="ts">
  // The film up front on Home: the poster blown up into a soft, slowly drifting backdrop with the
  // sharp poster, title and a Play button over it.
  import type { Item } from '../lib/api';
  import Icon from './Icon.svelte';
  import { play } from '../lib/actions';
  import { app, itemPath } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import { fmtTime } from '../lib/api';

  let { item, resume = false }: { item: Item; resume?: boolean } = $props();
  const title = $derived(item.kind === 'episode' ? (item.parentTitle ?? item.title) : item.title);
  const meta = $derived(
    item.kind === 'episode'
      ? `S${item.season ?? '?'} · E${item.index ?? '?'} · ${item.title}`
      : [item.year, item.genres?.slice(0, 2).join(', '), item.durationText].filter(Boolean).join(' · '),
  );
  const left = $derived(item.position && item.duration ? item.duration - item.position : 0);
</script>

<section class="hero chamfer" style="--tile: {tileColor(title, app.theme)}">
  {#if item.poster}
    {#key item.poster}
      <div class="back" style="background-image: url({item.poster})"></div>
    {/key}
  {/if}
  <div class="shade"></div>
  <div class="content">
    {#if item.poster && app.size !== 'compact'}
      <img class="poster chamfer" src={item.poster} alt="" />
    {/if}
    <div class="text">
      <span class="kicker label">{resume ? 'Continue watching' : 'Recently added'}</span>
      <h2 class="label" translate="no">{title}</h2>
      <p class="meta dim">{meta}</p>
      {#if item.overview && app.size !== 'compact'}<p class="ov" translate="no">{item.overview}</p>{/if}
      <div class="buttons">
        {#if item.playable}
          <button class="btn primary" onclick={() => play(item)}>
            <Icon name="play" size={18} />{resume && left > 0 ? `Resume · ${fmtTime(left)} left` : 'Play'}
          </button>
        {/if}
        <button class="btn" onclick={() => app.navigate(itemPath(item.id))}><Icon name="info" size={18} />Details</button>
      </div>
    </div>
  </div>
</section>

<style>
  .hero {
    position: relative;
    margin: 0 var(--gutter) 28px;
    min-height: clamp(300px, 46vh, 440px);
    border-radius: var(--radius-lg);
    overflow: hidden;
    background: radial-gradient(120% 120% at 70% 0%, color-mix(in srgb, var(--tile) 80%, white 10%), var(--tile) 50%, var(--bg));
    border: var(--hairline) solid var(--line);
    box-shadow: 0 30px 60px -30px rgba(0, 0, 0, 0.8), 0 var(--bevel) 0 rgba(0, 0, 0, 0.5);
    display: flex;
    align-items: flex-end;
    animation: rise 0.6s var(--ease) both;
    isolation: isolate;
  }
  .back {
    position: absolute;
    inset: -12%;
    background-size: cover;
    background-position: center 30%;
    filter: blur(28px) saturate(1.35) brightness(0.75);
    transform: scale(1.1);
    animation: drift 28s ease-in-out infinite alternate, fade 0.9s var(--ease);
    z-index: -2;
  }
  @keyframes drift {
    from { transform: scale(1.1) translate3d(-2%, -1%, 0); }
    to { transform: scale(1.18) translate3d(2%, 1.5%, 0); }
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
    aspect-ratio: 2/3;
    object-fit: cover;
    border-radius: var(--radius);
    box-shadow: 0 24px 50px -16px rgba(0, 0, 0, 0.9);
    animation: rise 0.7s 0.1s var(--ease) both;
  }
  .text {
    flex: 1;
    min-width: 0;
    animation: rise 0.7s 0.15s var(--ease) both;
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
</style>
