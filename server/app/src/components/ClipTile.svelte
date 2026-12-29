<script lang="ts">
  import { app } from '../lib/store.svelte';
  import { fmtTime } from '../lib/api';
  import { ago, sourceOf, type Clip } from '../lib/clips.svelte';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  let { clip, delay = 0 }: { clip: Clip; delay?: number } = $props();
  const waiting = $derived(clip.state === 'processing' && !sourceOf(clip));
</script>

<button class="tile" style="animation-delay: {delay}ms" onclick={() => { sound.play('confirm'); app.navigate(clip.url); }}>
  <span class="art chamfer">
    {#if clip.thumb}
      <span class="blur" style="background-image: url(/api/clips/{clip.id}/thumb)"></span>
      <img src="/api/clips/{clip.id}/thumb" alt="" loading="lazy" />
    {:else}
      <span class="none"><Icon name="gamepad" size={34} stroke={1.5} /></span>
    {/if}
    {#if waiting}
      <span class="tag">{clip.progress ? `Preparing ${Math.round(clip.progress * 100)}%` : 'Preparing'}</span>
    {:else if clip.duration}
      <span class="tag">{fmtTime(clip.duration)}</span>
    {/if}
    <span class="hover"><Icon name="play" size={26} /></span>
  </span>
  <span class="t" translate="no">{clip.title}</span>
  <span class="s dim">{[clip.game && clip.title !== `${clip.game} clip` ? clip.game : null, clip.by.name, ago(clip.added)].filter(Boolean).join(' · ')}</span>
</button>

<style>
  .tile {
    display: flex;
    flex-direction: column;
    text-align: left;
    min-width: 0;
    animation: rise 0.45s var(--ease) both;
  }
  .art {
    position: relative;
    display: block;
    width: 100%;
    aspect-ratio: 16/9;
    border-radius: var(--radius);
    overflow: hidden;
    background: var(--panel);
    margin-bottom: 9px;
    transition: transform 0.3s var(--ease);
  }
  .tile:active .art { transform: scale(0.98); }
  .blur {
    position: absolute;
    inset: -20px;
    background-size: cover;
    background-position: center;
    filter: blur(18px) brightness(0.55);
  }
  img {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    object-fit: contain;
  }
  .none {
    position: absolute;
    inset: 0;
    display: grid;
    place-items: center;
    color: var(--dim);
  }
  .tag {
    position: absolute;
    right: 7px;
    bottom: 7px;
    padding: 2px 7px;
    border-radius: 5px;
    background: rgba(0, 0, 0, 0.72);
    color: #fff;
    font-size: 12px;
    font-weight: 600;
    font-variant-numeric: tabular-nums;
  }
  .hover {
    position: absolute;
    inset: 0;
    display: grid;
    place-items: center;
    color: #fff;
    background: rgba(0, 0, 0, 0.32);
    opacity: 0;
    transition: opacity 0.2s;
  }
  @media (hover: hover) {
    .tile:hover .hover { opacity: 1; }
  }
  .t {
    font-weight: 600;
    font-size: 15px;
    line-height: 1.3;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
    overflow-wrap: anywhere;
  }
  .s {
    margin-top: 3px;
    font-size: 13px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
</style>
