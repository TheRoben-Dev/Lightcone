<script lang="ts">
  // A scene on someone's page: its picture, what it is from, and what they wrote.
  import { fmtTime } from '../lib/api';
  import { ago } from '../lib/clips.svelte';
  import { social, type Scene } from '../lib/social.svelte';
  import { app } from '../lib/store.svelte';
  import { fold } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { scene }: { scene: Scene } = $props();
  const hid = $derived(social.covered(scene));
</script>

<button class="tile" onclick={() => app.navigate(`/social/scene/${scene.id}`)}>
  <span class="art chamfer" data-tilt>
    <img class:hid src="/api/social/scenes/{scene.id}/thumb" alt="" loading="lazy" draggable="false" />
    {#if hid}<span transition:fold class="pill">Spoilers</span>{:else}<span class="hover"><Icon name="play" size={26} /></span>{/if}
    <span class="tag">{fmtTime(Math.round(scene.length))}</span>
  </span>
  <span class="t" translate="no">{scene.title}</span>
  <span class="s dim">{#if scene.season != null}<span translate="no">S{scene.season} · E{scene.number}{' · '}</span>{/if}<span>{ago(scene.added)}</span></span>
</button>

<style>
  .tile { display: flex; flex-direction: column; width: 100%; min-width: 0; text-align: left; }
  .art { position: relative; display: block; width: 100%; aspect-ratio: 16 / 9; margin-bottom: 9px; border-radius: var(--radius); overflow: hidden; background: #000; transition: transform 0.3s var(--ease); }
  .tile:active .art { transform: scale(0.98); }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; transition: filter 0.35s var(--ease); }
  .hid { filter: blur(18px) brightness(0.6); scale: 1.15; }
  .pill { position: absolute; inset: 0; margin: auto; width: fit-content; height: 28px; line-height: 28px; padding: 0 12px; border-radius: 999px; font-size: 13px; font-weight: 650; color: #fff; background: rgba(12, 9, 14, 0.72); }
  .tag { position: absolute; right: 7px; bottom: 7px; padding: 2px 7px; border-radius: 5px; background: rgba(0, 0, 0, 0.72); color: #fff; font-size: 12px; font-weight: 600; font-variant-numeric: tabular-nums; }
  .hover { position: absolute; inset: 0; display: grid; place-items: center; color: #fff; background: rgba(0, 0, 0, 0.32); opacity: 0; transition: opacity 0.2s; }
  @media (hover: hover) { .tile:hover .hover { opacity: 1; } }
  .t, .s { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .t { font-weight: 600; font-size: 15px; line-height: 1.3; }
  .s { margin-top: 3px; font-size: 13px; }
</style>
