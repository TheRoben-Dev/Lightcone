<script lang="ts">
  // One clip in the feed. The one in the middle of the screen plays without sound; a tap opens the full player.
  import { app } from '../lib/store.svelte';
  import { fmtTime } from '../lib/api';
  import { clipView as v, sourceOf, isShot, lineOf, type Clip } from '../lib/clips.svelte';
  import { openPerson } from '../lib/social.svelte';
  import { music } from '../lib/music.svelte';
  import { appear, fold } from '../lib/motion';
  import ClipComments from './ClipComments.svelte';
  import PostHead from './PostHead.svelte';
  import PostActs from './PostActs.svelte';
  import PostWords from './PostWords.svelte';
  import Icon from './Icon.svelte';

  let { clip, playing, wide, oncomments, ongame }: { clip: Clip; playing: boolean; /** Room for the comments beside the clip. */ wide: boolean; oncomments: () => void; ongame: () => void } = $props();
  let talk = $state<ReturnType<typeof ClipComments> | null>(null);
  const src = $derived(sourceOf(clip));
  const shot = $derived(isShot(clip));
  // An ultrawide screenshot keeps its shape when it has the width to itself.
  const shape = $derived(clip.width && clip.height ? Math.min(shot && !wide ? 2.4 : 16 / 9, Math.max(0.9, clip.width / clip.height)) : 16 / 9);
  /** Words of their own say more than a made-up title. */
  const caption = $derived(!clip.named && !!clip.description);
  let video = $state<HTMLVideoElement | null>(null);
  let live = $state(false);
  let left = $state(0);
  $effect(() => { if (!playing) live = false; });
  $effect(() => {
    if (!video) return;
    const el = video;
    el.muted = v.quiet;
    el.play().catch((e: DOMException) => {
      if (e.name !== 'NotAllowedError' || el.muted) return;
      v.quiet = true;   // sound needs a tap here first
    });
  });
  function sound() {
    v.quiet = !v.quiet;
    if (!v.quiet) music.pause();
    if (video) video.muted = v.quiet;
  }
</script>

{#snippet head()}
  <PostHead by={clip.by} at={clip.added}>
    {#snippet about()}{#if clip.game && shot}<span class="game" translate="no">{clip.game}</span>{:else if clip.game}<button class="game" onclick={() => { v.game = clip.game!; v.by = ''; v.seen = ''; v.q = ''; app.navigate('/clips'); }} translate="no">{clip.game}</button>{:else if clip.canEdit}<button class="game" onclick={ongame}>Add the game</button>{:else}<span>{shot ? 'shared a screenshot' : 'shared a clip'}</span>{/if}{/snippet}
    {#snippet end()}{#if clip.private}<span in:appear class="only" title={shot ? 'Only you see this screenshot' : 'Only you see this clip'}><Icon name="lock" size={14} /><span>Private</span></span>{/if}{/snippet}
  </PostHead>
{/snippet}

{#snippet about()}
  <button class="title" class:cap={caption} onclick={() => app.navigate(clip.url)} translate="no">{lineOf(clip)}</button>
  {#if clip.with.length}<p class="with"><span class="dim">with</span> {#each clip.with as w, i (w.id)}{i ? ', ' : ''}<button onclick={() => openPerson(w)} translate="no">{w.name}</button>{/each}</p>{/if}
  {#if clip.description && !caption}<p class="desc" translate="no">{clip.description}</p>{/if}
{/snippet}

<article class="post panel" class:wide data-post={clip.id} data-clip={clip.id}>
  {#if !wide}{@render head()}{/if}
  <div class="media" style="aspect-ratio: {shape}">
    {#if clip.thumb}
      {#if shape !== clip.width / clip.height || wide}<span class="blur" style="background-image: url(/api/clips/{clip.id}/thumb)"></span>{/if}
      <img src="/api/clips/{clip.id}/{shot ? 'picture' : 'thumb'}" alt={shot ? lineOf(clip) : ''} loading="lazy" decoding="async" />
    {:else}
      <span class="none"><Icon name={shot ? 'image' : 'gamepad'} size={44} stroke={1.4} /></span>
    {/if}
    {#if playing && src}
      <!-- svelte-ignore a11y_media_has_caption -->
      <video bind:this={video} {src} class:live muted playsinline loop preload="auto" onplaying={() => (live = true)} ontimeupdate={() => (left = Math.max(0, clip.duration - (video?.currentTime ?? 0)))}></video>
    {/if}
    <button class="open" onclick={() => app.navigate(clip.url)} aria-label="Open {lineOf(clip)}"></button>
    {#if clip.state === 'processing' && !src && !(shot && clip.thumb)}
      <span in:appear class="tag">{clip.progress ? `Preparing ${Math.round(clip.progress * 100)}%` : 'Preparing'}</span>
    {:else if clip.duration}
      <span class="tag">{fmtTime(live ? left : clip.duration)}</span>
    {/if}
    {#if live}<button transition:fold class="sound" onclick={sound} aria-label={v.quiet ? 'Sound on' : 'Mute'}><Icon name={v.quiet ? 'mute' : 'audio'} size={19} /></button>{/if}
  </div>

  {#if wide}
    <div class="beside"><div class="hold">
      {@render head()}
      <ClipComments bind:this={talk} {clip} chat>
        {#snippet top()}<div class="about">{@render about()}</div>{/snippet}
        {#snippet foot()}<div class="foot"><PostActs of={clip} oncomments={() => talk?.focus()} /></div>{/snippet}
      </ClipComments>
    </div></div>
  {:else}
    <PostActs of={clip} {oncomments} />
    <div class="words">
      {@render about()}
      <PostWords of={clip} {oncomments} />
    </div>
  {/if}
</article>

<style>
  .post { border-radius: var(--radius-lg); overflow: hidden; }
  .game { color: var(--accent-text); font-weight: 600; }
  .only { display: flex; align-items: center; gap: 6px; padding: 5px 10px; border-radius: var(--radius); background: var(--panel-hi); color: var(--dim); font-size: 12.5px; font-weight: 600; }
  .media { position: relative; width: 100%; max-height: 74vh; overflow: hidden; background: #000; }
  .media img, video { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
  video { opacity: 0; transition: opacity 0.25s; }
  video.live { opacity: 1; }
  .blur { position: absolute; inset: -24px; background-size: cover; background-position: center; filter: blur(22px) brightness(0.5); }
  .none { position: absolute; inset: 0; display: grid; place-items: center; color: rgba(255, 255, 255, 0.5); }
  .open { position: absolute; inset: 0; }
  .open:focus-visible { outline-offset: -4px; }
  .tag { position: absolute; left: 12px; bottom: 12px; padding: 3px 8px; border-radius: 6px; background: rgba(0, 0, 0, 0.66); color: #fff; font-size: 12.5px; font-weight: 600; font-variant-numeric: tabular-nums; pointer-events: none; }
  .sound { position: absolute; right: 8px; bottom: 8px; display: grid; place-items: center; width: 44px; height: 44px; border-radius: 50%; color: #fff; }
  .sound::before { content: ''; position: absolute; inset: 4px; border-radius: 50%; background: rgba(0, 0, 0, 0.6); z-index: -1; }
  .sound { isolation: isolate; }
  .words { padding: 0 15px 15px; }
  .title { display: block; margin-top: 5px; text-align: left; font-size: 16.5px; font-weight: 700; line-height: 1.3; overflow-wrap: anywhere; }
  /* A caption reads like something said, not like a headline. */
  .title.cap { font-weight: 500; line-height: 1.42; white-space: pre-wrap; display: -webkit-box; -webkit-line-clamp: 7; line-clamp: 7; -webkit-box-orient: vertical; overflow: hidden; }
  .with { margin: 4px 0 0; font-size: 14.5px; }
  .with button { font-weight: 600; }
  @media (hover: hover) { .with button:hover { text-decoration: underline; text-underline-offset: 3px; } }
  .words > .desc { margin-top: 4px; }
  .desc { font-size: 15px; line-height: 1.45; white-space: pre-wrap; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .wide { display: grid; grid-template-columns: minmax(0, 1fr) clamp(310px, 30%, 420px); }
  .wide .media { min-height: 400px; }
  .beside { position: relative; min-width: 0; container-type: inline-size; }
  @container (max-width: 359px) { .only { padding: 6px; } .only span { display: none; } }
  .hold { position: absolute; inset: 0; display: flex; flex-direction: column; }
  .about { padding: 0 15px 6px; }
  .about .desc { margin: 4px 0 0; }
  .foot { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
</style>
