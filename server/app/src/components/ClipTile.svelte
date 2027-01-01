<script lang="ts">
  import { appear } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import { fmtTime } from '../lib/api';
  import { ago, isShot, lineOf, sourceOf, type Clip } from '../lib/clips.svelte';
  import Icon from './Icon.svelte';

  let { clip, picking = false, picked = false, onpick }: { clip: Clip; /** Tapping picks the clip instead of opening it. */ picking?: boolean; picked?: boolean; onpick?: (e: MouseEvent) => void } = $props();
  const waiting = $derived(clip.state === 'processing' && !sourceOf(clip) && !clip.thumb);
  const shot = $derived(isShot(clip));
</script>

<button class="tile" class:picking class:picked class:other={picking && !clip.mine} disabled={picking && !clip.mine} aria-pressed={picking ? picked : undefined} onclick={(e) => { if (onpick && (picking || e.ctrlKey || e.metaKey)) onpick(e); else app.navigate(clip.url); }}>
  <span class="art chamfer" data-tilt>
    {#if clip.thumb}
      <span in:appear class="blur" style="background-image: url(/api/clips/{clip.id}/thumb)"></span>
      <img in:appear src="/api/clips/{clip.id}/thumb" alt="" loading="lazy" />
    {:else}
      <span in:appear class="none"><Icon name={shot ? 'image' : 'gamepad'} size={34} stroke={1.5} /></span>
    {/if}
    {#if clip.private}<span in:appear class="only" title={shot ? 'Only you see this screenshot' : 'Only you see this clip'}><Icon name="lock" size={13} />Private</span>{/if}
    {#if waiting}
      <span in:appear class="tag">{clip.progress ? `Preparing ${Math.round(clip.progress * 100)}%` : 'Preparing'}</span>
    {:else if clip.duration}
      <span in:appear class="tag">{fmtTime(clip.duration)}</span>
    {/if}
    {#if picking && clip.mine}<span in:appear class="check">{#if picked}<span in:appear><Icon name="check" size={16} stroke={2.6} /></span>{/if}</span>{/if}
    <span class="hover"><Icon name={shot ? 'expand' : 'play'} size={26} /></span>
  </span>
  <span class="t" translate="no">{lineOf(clip)}</span>
  <span class="s dim"><span translate="no">{clip.game && (clip.named || clip.description) ? `${clip.game} · ` : ''}{clip.by.name}{' · '}</span><span>{ago(clip.added)}</span></span>
</button>

<style>
  .tile {
    display: flex;
    flex-direction: column;
    text-align: left;
    min-width: 0;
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
  .art::after {
    content: '';
    position: absolute;
    inset: 0;
    border-radius: inherit;
    box-shadow: inset 0 0 0 3px var(--accent);
    opacity: 0;
    transition: opacity 0.18s;
    pointer-events: none;
  }
  .picked .art::after { opacity: 1; }
  .picked .art { transform: scale(0.97); }
  .tile { transition: opacity 0.22s; }
  .other { opacity: 0.35; }
  .picking .hover { display: none; }
  .check {
    position: absolute;
    right: 8px;
    top: 8px;
    display: grid;
    place-items: center;
    width: 26px;
    height: 26px;
    border-radius: 50%;
    background: rgba(0, 0, 0, 0.5);
    box-shadow: inset 0 0 0 2px rgba(255, 255, 255, 0.85);
    color: var(--on-accent);
    transition: background-color 0.18s, box-shadow 0.18s;
  }
  .check span { display: grid; }
  .picked .check { background: var(--accent); box-shadow: inset 0 0 0 2px var(--accent); }
  .only {
    position: absolute;
    left: 7px;
    top: 7px;
    display: flex;
    align-items: center;
    gap: 5px;
    padding: 3px 8px 3px 6px;
    border-radius: 5px;
    background: rgba(0, 0, 0, 0.72);
    color: #fff;
    font-size: 12px;
    font-weight: 600;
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
