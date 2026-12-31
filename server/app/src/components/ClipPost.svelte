<script lang="ts">
  // One clip in the feed. The one in the middle of the screen plays without sound; a tap opens the full player.
  import { app } from '../lib/store.svelte';
  import { fmtTime } from '../lib/api';
  import { clipView as v, sourceOf, copyText, ago, nameOf, type Clip } from '../lib/clips.svelte';
  import { music } from '../lib/music.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import ClipBubble from './ClipBubble.svelte';
  import ClipComments from './ClipComments.svelte';
  import ClipSay from './ClipSay.svelte';
  import ClipLike from './ClipLike.svelte';
  import Icon from './Icon.svelte';

  let { clip, playing, wide, oncomments, ongame }: { clip: Clip; playing: boolean; /** Room for the comments beside the clip. */ wide: boolean; oncomments: () => void; ongame: () => void } = $props();
  let talk = $state<ReturnType<typeof ClipComments> | null>(null);
  const src = $derived(sourceOf(clip));
  const shape = $derived(clip.width && clip.height ? Math.min(16 / 9, Math.max(0.9, clip.width / clip.height)) : 16 / 9);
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
  async function link() {
    const url = location.origin + clip.url;
    if (await copyText(url)) app.notify(clip.private ? 'Link copied. Only you can open it while the clip is private.' : 'Link copied. It opens for anyone signed in here.', 'good');
    else app.notify(url);
  }
</script>

{#snippet head()}
  <header>
    <Avatar account={clip.by as never} size={40} />
    <div class="who">
      <button class="name" onclick={() => { v.by = clip.by.id; }} translate="no">{clip.by.name}</button>
      <span class="dim sub"><span>{ago(clip.added)}</span>{#if clip.game}<span class="dot" aria-hidden="true">·</span><button class="game" onclick={() => { v.game = clip.game!; }} translate="no">{clip.game}</button>{:else if clip.canEdit}<span class="dot" aria-hidden="true">·</span><button class="game" onclick={ongame}>Add the game</button>{/if}</span>
    </div>
    {#if clip.private}<span in:appear class="only" title="Only you see this clip"><Icon name="lock" size={14} /><span>Private</span></span>{/if}
  </header>
{/snippet}

{#snippet acts()}
  <div class="acts">
    <ClipLike {clip} />
    <button class="btn ghost" onclick={() => (wide ? talk?.focus() : oncomments())} aria-label="Comments"><Icon name="comment" size={21} /><span class="n">{clip.comments || ''}</span></button>
    <button class="btn ghost" onclick={link} aria-label="Copy link" title="Copy link"><Icon name="link" size={20} /></button>
  </div>
{/snippet}

{#snippet liked()}
  {#if clip.liked || clip.likers.length}
    {@const others = clip.likes - (clip.liked ? 1 : 0) - clip.likers.length}
    <p transition:fold class="small dim likes"><span>Liked by</span> {#if clip.liked}<b>you</b>{/if}{#each clip.likers as n, i}{i > 0 || clip.liked ? ', ' : ''}<b translate="no">{n}</b>{/each}{#if others > 0}<span translate="no"> +{others}</span>{/if}</p>
  {/if}
{/snippet}

{#snippet about()}
  <button class="title" onclick={() => app.navigate(clip.url)} translate="no">{nameOf(clip)}</button>
  {#if clip.description}<p class="desc" translate="no">{clip.description}</p>{/if}
{/snippet}

<article class="post panel" class:wide data-clip={clip.id}>
  {#if !wide}{@render head()}{/if}
  <div class="media" style="aspect-ratio: {shape}">
    {#if clip.thumb}
      {#if shape !== clip.width / clip.height || wide}<span class="blur" style="background-image: url(/api/clips/{clip.id}/thumb)"></span>{/if}
      <img src="/api/clips/{clip.id}/thumb" alt="" loading="lazy" decoding="async" />
    {:else}
      <span class="none"><Icon name="gamepad" size={44} stroke={1.4} /></span>
    {/if}
    {#if playing && src}
      <!-- svelte-ignore a11y_media_has_caption -->
      <video bind:this={video} {src} class:live muted playsinline loop preload="auto" onplaying={() => (live = true)} ontimeupdate={() => (left = Math.max(0, clip.duration - (video?.currentTime ?? 0)))}></video>
    {/if}
    <button class="open" onclick={() => app.navigate(clip.url)} aria-label="Open {nameOf(clip)}"></button>
    {#if clip.state === 'processing' && !src}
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
        {#snippet foot()}<div class="foot">{@render acts()}{@render liked()}</div>{/snippet}
      </ClipComments>
    </div></div>
  {:else}
    {@render acts()}
    <div class="words">
      {@render liked()}
      {@render about()}
      {#if clip.comments > clip.lately.length}<button transition:fold class="dim small more" onclick={oncomments}>View all {clip.comments} comments</button>{/if}
      <div class="lately" use:flow>
        {#each clip.lately as x (x.id)}<button class="line" onclick={oncomments}><ClipBubble comment={x} size={30} /></button>{/each}
      </div>
      <div class="say"><ClipSay {clip} size={30} /></div>
    </div>
  {/if}
</article>

<style>
  .post { border-radius: var(--radius-lg); overflow: hidden; }
  header { display: flex; align-items: center; gap: 12px; padding: 12px 14px; }
  .who { flex: 1; min-width: 0; display: grid; gap: 1px; justify-items: start; }
  .name { font-weight: 700; font-size: 15.5px; }
  .sub { font-size: 13.5px; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; text-transform: none; }
  .dot { margin: 0 5px; }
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
  .acts { display: flex; gap: 2px; padding: 4px 5px 0; }
  .acts .btn { padding: 0 10px; gap: 7px; }
  .n { font-variant-numeric: tabular-nums; min-width: 1ch; text-align: left; }
  .words { padding: 0 15px 15px; }
  .words > p { margin: 0; }
  .small { font-size: 13.5px; }
  .small b { color: var(--text); font-weight: 600; }
  .title { display: block; margin-top: 5px; text-align: left; font-size: 16.5px; font-weight: 700; line-height: 1.3; overflow-wrap: anywhere; }
  .words > .desc { margin-top: 4px; }
  .desc { font-size: 15px; line-height: 1.45; white-space: pre-wrap; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .more { min-height: 34px; margin-top: 4px; font-weight: 600; }
  .lately { display: grid; }
  .line { display: flex; align-items: flex-start; gap: 9px; width: 100%; padding: 5px 0; text-align: left; }
  .line :global(p) { display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .say { margin-top: 10px; }
  .wide { display: grid; grid-template-columns: minmax(0, 1fr) clamp(310px, 30%, 420px); }
  .wide .media { min-height: 400px; }
  .beside { position: relative; min-width: 0; container-type: inline-size; }
  @container (max-width: 359px) { .only { padding: 6px; } .only span { display: none; } }
  .hold { position: absolute; inset: 0; display: flex; flex-direction: column; }
  .wide header { padding: 14px 14px 10px; }
  .about { padding: 0 15px 6px; }
  .about .desc { margin: 4px 0 0; }
  .foot { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
  .foot .likes { margin: 0; padding: 0 15px; }
</style>
