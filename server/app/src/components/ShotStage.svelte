<script lang="ts">
  // A screenshot on its own page. A tap fills the window with it at full quality, another shows it pixel for pixel.
  import { lineOf, type Clip } from '../lib/clips.svelte';
  import { appear, fadeIn, fadeOut, steady } from '../lib/motion';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';

  let { clip }: { clip: Clip | null } = $props();
  const shape = $derived(clip?.width && clip.height ? Math.min(2.4, Math.max(0.8, clip.width / clip.height)) : 16 / 9);
  const at = $derived(clip ? `/api/clips/${clip.id}` : '');
  let bad = $state(false);
  let big = $state(false);
  let sharp = $state(false);
  let zoom = $state(0);
  let box = $state<HTMLElement | null>(null);
  let img = $state<HTMLImageElement | null>(null);
  let opener = $state<HTMLElement | null>(null);

  function open() {
    if (tv.on) return;
    zoom = 0;
    sharp = false;
    big = true;
  }
  function close() {
    big = false;
    opener?.focus({ preventScroll: true });
  }
  function portal(node: HTMLElement) {
    document.body.appendChild(node);
    node.focus({ preventScroll: true });
    return { destroy: () => node.remove() };
  }

  // ---- closer, around the spot that was tapped
  let moved = false;
  function closer(e: MouseEvent) {
    if (moved || !img || !box) return;
    if (zoom) return void (zoom = 0);
    const r = img.getBoundingClientRect();
    const k = Math.min(r.width / img.naturalWidth, r.height / img.naturalHeight);
    const w = img.naturalWidth * k, h = img.naturalHeight * k;
    // One dot of the picture for each dot of the screen, and on a phone at least twice as large.
    const to = Math.max(img.naturalWidth / devicePixelRatio, innerWidth < 700 ? w * 2.2 : 0);
    if (to < w * 1.15) return;
    const x = Math.min(1, Math.max(0, (e.clientX - r.left - (r.width - w) / 2) / w)), y = Math.min(1, Math.max(0, (e.clientY - r.top - (r.height - h) / 2) / h));
    zoom = to;
    requestAnimationFrame(() => box?.scrollTo(to * x - innerWidth / 2, (to * h) / w * y - innerHeight / 2));
  }
  // A mouse drags it; fingers scroll it by themselves.
  let from: { x: number; y: number; l: number; t: number } | null = null;
  function down(e: PointerEvent) {
    moved = false;
    if (zoom && e.pointerType === 'mouse' && box) from = { x: e.clientX, y: e.clientY, l: box.scrollLeft, t: box.scrollTop };
  }
  function drag(e: PointerEvent) {
    if (!from || !box) return;
    if (Math.abs(e.clientX - from.x) + Math.abs(e.clientY - from.y) > 5) moved = true;
    box.scrollTo(from.l - (e.clientX - from.x), from.t - (e.clientY - from.y));
  }
</script>

<svelte:window onkeydowncapture={(e) => { if (big && e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); close(); } }} onpointerup={() => (from = null)} />

<button bind:this={opener} class="stage chamfer" style="--shape: {shape}" disabled={!clip || tv.on || bad} onclick={open} aria-label="Show it full size" title="Show it full size">
  {#if clip && !bad && clip.state !== 'failed'}
    {#if clip.thumb}<span class="blur" style="background-image: url({at}/thumb)"></span>{/if}
    <img in:appear src="{at}/picture" alt={lineOf(clip)} onerror={() => (bad = true)} />
    {#if !tv.on}<span class="hint"><Icon name="expand" size={18} /></span>{/if}
  {:else if clip}
    <span in:appear class="no"><Icon name="image" size={40} stroke={1.4} /><span>{clip.error ?? 'This screenshot can’t be shown here.'}</span></span>
  {:else}
    <span class="skeleton fill"></span>
  {/if}
</button>

{#if big && clip}
  <div class="full" use:portal bind:this={box} tabindex="-1" role="dialog" aria-modal="true" aria-label="Screenshot" in:fadeIn|global out:fadeOut onintrostart={steady} onoutrostart={steady}>
    <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_noninteractive_element_interactions -->
    <div class="hold" class:near={zoom} onpointerdown={down} onpointermove={drag} onclick={(e) => { if (e.target !== e.currentTarget) closer(e); else if (!moved) close(); }} role="presentation">
      <img bind:this={img} class:zoomed={zoom} style={zoom ? `width: ${zoom}px` : ''} src={sharp || clip.size > 4e6 ? `${at}/picture?full=true` : `${at}/picture`} onload={() => (sharp = true)} alt={lineOf(clip)} draggable="false" />
    </div>
    <button class="x" onclick={close} aria-label="Close"><Icon name="x" size={22} /></button>
  </div>
{/if}

<style>
  .stage { position: relative; display: block; width: 100%; aspect-ratio: var(--shape); max-height: calc(100dvh - 210px); border-radius: var(--radius); overflow: hidden; background: #000; color: #fff; cursor: zoom-in; animation: rise 0.45s var(--ease) both; }
  .stage:disabled { cursor: default; opacity: 1; }
  .stage img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
  .blur { position: absolute; inset: -30px; background-size: cover; background-position: center; filter: blur(26px) brightness(0.45); }
  .fill { position: absolute; inset: 0; }
  .no { position: absolute; inset: 0; display: grid; place-content: center; justify-items: center; gap: 12px; padding: 20px; color: rgba(255, 255, 255, 0.75); }
  .hint { position: absolute; right: 10px; bottom: 10px; display: grid; place-items: center; width: 38px; height: 38px; border-radius: 50%; background: rgba(0, 0, 0, 0.6); }
  .full { position: fixed; inset: 0; z-index: 95; overflow: auto; overscroll-behavior: contain; scrollbar-width: none; background: #000; outline: none; }
  .hold { display: grid; place-items: center; min-width: 100%; min-height: 100%; width: max-content; }
  .hold:not(.near) { width: 100%; height: 100%; }
  .full img { display: block; width: 100%; height: 100dvh; object-fit: contain; cursor: zoom-in; user-select: none; -webkit-user-select: none; }
  .full img.zoomed { height: auto; max-width: none; cursor: grab; }
  .full img.zoomed:active { cursor: grabbing; }
  .x { position: fixed; right: calc(14px + var(--safe-right)); top: calc(14px + var(--safe-top)); display: grid; place-items: center; width: 46px; height: 46px; border-radius: 50%; background: rgba(0, 0, 0, 0.62); color: #fff; }
  @media (max-width: 599px) { .stage { max-height: 72dvh; } }
</style>
