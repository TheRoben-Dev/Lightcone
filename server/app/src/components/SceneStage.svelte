<script module lang="ts">
  /** Stops the one that plays: there is never more than one. */
  let quit: (() => void) | null = null;
  /** Paused by hand: they stay that way, also after scrolling away or opening another page, until play is pressed. */
  const paused = new Set<string>();
</script>

<script lang="ts">
  // Where a scene plays: in the feed without sound as it comes by, in a chat when it is tapped. It has no controls
  // of the browser's own, which would offer a download. A spoiler stays blurred until it is tapped.
  import { untrack } from 'svelte';
  import { fmtTime } from '../lib/api';
  import { clipView as v } from '../lib/clips.svelte';
  import { social, type SceneCard } from '../lib/social.svelte';
  import { appear, fold } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { scene, auto = false }: { scene: SceneCard; /** It starts by itself, and over again. */ auto?: boolean } = $props();
  const at = $derived(`/api/social/scenes/${scene.id}`);
  const hid = $derived(social.covered(scene));
  /** Tapped to play, or to stop. */
  let asked = $state(false);
  // svelte-ignore state_referenced_locally
  let held = $state(paused.has(scene.id));
  /** Another one started. This one may start by itself again once it has been out of sight. */
  let gaveWay = $state(false);
  /** There is a picture of its own to stand still on. */
  let begun = $state(false);
  const on = $derived(!hid && (asked || (auto && !held && !gaveWay)));
  function hold(now: boolean) {
    held = now;
    if (now) paused.add(scene.id);
    else paused.delete(scene.id);
  }
  let box = $state<HTMLElement | null>(null);
  let video = $state<HTMLVideoElement | null>(null);
  let live = $state(false);
  let time = $state(0);
  const there = $derived(on || (begun && (held || gaveWay) && !hid));
  $effect(() => { if (on) begun = true; });
  $effect(() => { if (!there) { live = begun = false; time = 0; } });
  $effect(() => {
    const el = video;
    if (!el) return;
    if (!on) return el.pause();
    const end = () => {
      if (asked || auto) gaveWay = true;
      asked = false;
    };
    untrack(() => {
      if (quit !== end) quit?.();
      quit = end;
    });
    el.muted = v.quiet;
    el.play().catch((e: DOMException) => {
      if (e.name !== 'NotAllowedError' || el.muted) return;
      v.quiet = true;   // sound needs a tap here first
    });
    return () => { if (quit === end) quit = null; };
  });
  // Out of sight it stops. What was paused stays paused: the feed may still be about to start this one.
  $effect(() => {
    if (!box) return;
    const io = new IntersectionObserver(([e]) => { if (!e.isIntersecting) asked = gaveWay = false; });
    io.observe(box);
    return () => io.disconnect();
  });
  function tap() {
    if (hid) social.uncover(scene.id);
    else if (on) {
      asked = false;
      hold(true);
      return;
    }
    // Asked for, so with its sound.
    if (!held) v.quiet = false;
    hold(false);
    gaveWay = false;
    asked = true;
  }
  function ended() {
    asked = false;
    gaveWay = false;
  }
</script>

<div class="stage" bind:this={box} oncontextmenu={(e) => e.preventDefault()} role="group" aria-label="Scene">
  <img class:hid src="{at}/thumb" alt="" loading="lazy" decoding="async" draggable="false" />
  {#if there}
    <!-- svelte-ignore a11y_media_has_caption -->
    <video bind:this={video} src="{at}/video" class:live muted playsinline preload="auto" loop={auto} disablepictureinpicture disableremoteplayback controlslist="nodownload noplaybackrate"
      onplaying={() => (live = true)} ontimeupdate={() => (time = video?.currentTime ?? 0)} onended={ended}></video>
  {/if}
  <button class="tap" onclick={tap} aria-label={hid ? 'Spoilers. Tap to watch' : on ? 'Pause' : 'Play'}>
    {#if hid}<span transition:fold class="pill"><Icon name="eye" size={17} /><span>Spoilers. Tap to watch</span></span>
    {:else if !on}<span in:appear class="go"><Icon name="play" size={26} /></span>{/if}
  </button>
  {#if !hid}<span in:appear class="tag">{fmtTime(Math.max(0, Math.ceil(scene.length - time)))}</span>{/if}
  {#if live}
    <button transition:fold class="sound" onclick={() => (v.quiet = !v.quiet)} aria-label={v.quiet ? 'Sound on' : 'Mute'}><Icon name={v.quiet ? 'mute' : 'audio'} size={19} /></button>
    <span class="line" style="scale: {Math.min(1, time / scene.length)} 1"></span>
  {/if}
</div>

<style>
  .stage { position: absolute; inset: 0; overflow: hidden; -webkit-touch-callout: none; user-select: none; -webkit-user-select: none; }
  img, video { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
  img { transition: filter 0.35s var(--ease), scale 0.35s var(--ease); }
  .hid { filter: blur(26px) brightness(0.6); scale: 1.15; }
  video { opacity: 0; transition: opacity 0.25s; }
  video.live { opacity: 1; }
  .tap { position: absolute; inset: 0; display: grid; place-items: center; color: #fff; }
  .tap:focus-visible { outline-offset: -4px; }
  .go { display: grid; place-items: center; width: 58px; height: 58px; padding-left: 3px; border-radius: 50%; background: rgba(0, 0, 0, 0.55); transition: scale 0.2s var(--ease); }
  .pill { display: inline-flex; align-items: center; gap: 8px; min-height: 38px; padding: 0 15px; border-radius: 999px; font-size: 14px; font-weight: 650; background: rgba(12, 9, 14, 0.72); transition: scale 0.2s var(--ease); }
  @media (hover: hover) { .tap:hover .go, .tap:hover .pill { scale: 1.05; } }
  .tap:active .go, .tap:active .pill { scale: 0.95; }
  .tag { position: absolute; left: 10px; bottom: 10px; padding: 3px 8px; border-radius: 6px; background: rgba(0, 0, 0, 0.66); color: #fff; font-size: 12.5px; font-weight: 600; font-variant-numeric: tabular-nums; pointer-events: none; }
  .sound { position: absolute; right: 6px; bottom: 6px; display: grid; place-items: center; width: 44px; height: 44px; border-radius: 50%; color: #fff; isolation: isolate; }
  .sound::before { content: ''; position: absolute; inset: 4px; border-radius: 50%; background: rgba(0, 0, 0, 0.6); z-index: -1; }
  .line { position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--accent); transform-origin: 0 0; transition: scale 0.25s linear; pointer-events: none; }
</style>
