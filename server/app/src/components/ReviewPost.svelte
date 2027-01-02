<script lang="ts">
  // One review in the feed. A movie's is its ticket, lying on the film's own colours; a show has no
  // ticket, so its poster stands there instead.
  import { app, itemPath } from '../lib/store.svelte';
  import type { Item } from '../lib/api';
  import { play, toggleWatchlist } from '../lib/actions';
  import { reviewName, social, socialApi, talk, type Review } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import ClipComments from './ClipComments.svelte';
  import Cover from './Cover.svelte';
  import Covered from './Covered.svelte';
  import Icon from './Icon.svelte';
  import PostActs from './PostActs.svelte';
  import PostHead from './PostHead.svelte';
  import PostWords from './PostWords.svelte';
  import Sheet from './Sheet.svelte';
  import Stars from './Stars.svelte';
  import TicketStub from './TicketStub.svelte';

  let { review, wide, oncomments, ongone }: { review: Review; /** Room for the comments beside it. */ wide: boolean; oncomments: () => void; ongone?: () => void } = $props();
  let chat = $state<ReturnType<typeof ClipComments> | null>(null);
  let menu = $state(false);
  let all = $state(false);
  const long = $derived((review.text?.length ?? 0) > 420 || (review.text?.split('\n').length ?? 0) > 7);
  const may = $derived(!tv.on && (review.mine || app.isAdmin));
  const open = () => { if (review.page) app.navigate(itemPath(review.page)); };

  async function later() {
    const item = await toggleWatchlist(review.item!);
    if (item) talk.put({ ...review, item });
  }
  function edit() {
    menu = false;
    app.review = { item: review.item ?? ({ id: review.ticket?.itemId ?? '', title: review.title, kind: review.kind } as Item), ticket: review.ticket ?? null, rate: true, again: true, season: review.season != null ? { number: review.season, title: review.seasonTitle ?? `Season ${review.season}` } : null };
  }
  async function pin() {
    menu = false;
    try {
      const { pinned } = await socialApi.pin('review:' + review.id, !review.pinned);
      talk.put({ ...review, pinned });
      app.dirty++;
      app.notify(pinned ? 'On your top shelf' : 'Off your top shelf', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function remove() {
    menu = false;
    if (!confirm(`Delete the review of ${reviewName(review)}? Its likes and comments go too.`)) return;
    try {
      await socialApi.remove(review.id);
      social.drop(review.id);
      app.notify('Review deleted', 'good');
      ongone?.();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

{#snippet head()}
  <PostHead by={review.by} at={review.added}>
    {#snippet about()}<span>{review.kind === 'movie' ? 'reviewed a movie' : review.season != null ? 'reviewed a season' : 'reviewed a show'}</span>{#if review.edited}<span class="ed">edited</span>{/if}{/snippet}
    {#snippet end()}
      {#if !review.shared}<span class="only" title="Only you see this review"><Icon name="lock" size={14} /></span>{/if}
      {#if may}<button class="btn ghost round" onclick={() => (menu = true)} aria-label="More" aria-haspopup="dialog"><Icon name="more" stroke={3} /></button>{/if}
    {/snippet}
  </PostHead>
{/snippet}

{#snippet body()}
  <div class="body" class:show={review.kind === 'show'}>
    {#if review.poster}<span class="blur" style="background-image: url('{review.poster}')"></span>{/if}
    {#if review.ticket}
      <button class="tick" onclick={open} disabled={!review.page} aria-label={review.title} data-raw><TicketStub ticket={review.ticket} brief={!wide} /></button>
    {:else}
      <button class="poster chamfer" onclick={open} disabled={!review.page} aria-label={review.title} data-raw>{#if review.poster}<Cover src={review.poster} />{:else}<span translate="no">{review.title}</span>{/if}</button>
    {/if}
    <div class="say">
      {#if !review.ticket}
        <button class="title" onclick={open} disabled={!review.page} translate="no">{review.title}</button>
        {#if review.season != null}<span class="se">{review.seasonTitle}</span>{/if}
        <span class="meta" translate="no">{[review.year, review.genre].filter(Boolean).join(' · ')}</span>
        {#if review.points}<Stars value={review.points} size={22} />{/if}
      {/if}
      {#if review.text}<Covered {review}><p class:cut={long && !all} translate="no">{review.text}</p></Covered>{/if}
      {#if long && !all && !social.covered(review)}<button transition:fold class="lnk" onclick={() => (all = true)}>Read all of it</button>{/if}
      {#if review.item || review.page}
        <div class="btns">
          {#if review.item?.playable && review.kind === 'movie'}<button class="btn primary" onclick={() => play(review.item!)}><Icon name="play" size={18} />Play</button>
          {:else if review.page}<button class="btn primary" onclick={open}>{review.kind === 'movie' ? 'Movie page' : 'Show page'}</button>{/if}
          {#if review.item}<button class="btn glass" onclick={later}><Icon name={review.item.onWatchlist ? 'bookmark-fill' : 'bookmark'} size={18} />{review.item.onWatchlist ? 'On your watchlist' : 'Watchlist'}</button>{/if}
        </div>
      {/if}
    </div>
  </div>
{/snippet}

<article class="post panel" class:wide data-post={review.id}>
  {#if wide}
    {@render body()}
    <div class="beside"><div class="hold">
      {@render head()}
      <ClipComments bind:this={chat} clip={review} chat>
        {#snippet foot()}<div class="foot"><PostActs of={review} oncomments={() => chat?.focus()} /></div>{/snippet}
      </ClipComments>
    </div></div>
  {:else}
    {@render head()}
    {@render body()}
    <PostActs of={review} {oncomments} />
    <div class="words"><PostWords of={review} {oncomments} /></div>
  {/if}
</article>

<Sheet raw open={menu} onclose={() => (menu = false)} title={reviewName(review)}>
  <div class="menu">
    {#if review.mine}<button class="row" onclick={edit}><Icon name="edit" /><span>Change the review</span></button>{#if review.shared}<button class="row" onclick={pin}><Icon name="pin" /><span>{review.pinned ? 'Take it off your top shelf' : 'Pin to your top shelf'}</span></button>{/if}{/if}
    <button class="row bad" onclick={remove}><Icon name="trash" /><span>Delete the review</span></button>
  </div>
</Sheet>

<style>
  .post { border-radius: var(--radius-lg); overflow: hidden; }
  .ed::before { content: '·'; margin: 0 5px; }
  .only { color: var(--dim); display: grid; }
  .body { position: relative; overflow: hidden; display: grid; align-content: center; justify-items: center; gap: 18px; padding: 22px 16px 20px; color: #f6f1ea; background: #17131a; }
  .blur { position: absolute; inset: -40px; background-size: cover; background-position: center; filter: blur(34px) brightness(0.36) saturate(1.15); }
  .tick { position: relative; display: block; width: min(620px, 100%); rotate: -1.2deg; text-align: left; transition: rotate 0.4s var(--ease), scale 0.4s var(--ease); }
  @media (hover: hover) { .tick:not(:disabled):hover { rotate: 0deg; scale: 1.01; } }
  .tick:focus-visible { outline-offset: 6px; }
  .say { position: relative; width: min(620px, 100%); display: grid; gap: 14px; justify-items: start; }
  .say p { margin: 0; font-size: 16px; line-height: 1.52; white-space: pre-wrap; overflow-wrap: anywhere; text-wrap: pretty; }
  .cut { display: -webkit-box; -webkit-line-clamp: 7; line-clamp: 7; -webkit-box-orient: vertical; overflow: hidden; }
  .lnk { min-height: 32px; margin: -10px 0; font-weight: 600; font-size: 14.5px; text-decoration: underline; text-underline-offset: 3px; }
  .btns { display: flex; flex-wrap: wrap; gap: 10px; }
  .glass { background: rgba(255, 255, 255, 0.16); color: #fff; }
  @media (hover: hover) { .glass:hover { background: rgba(255, 255, 255, 0.24); } }
  .poster { position: relative; flex: none; width: 128px; aspect-ratio: 2 / 3; border-radius: calc(var(--radius) * 0.8); overflow: hidden; background: #2a222c; box-shadow: 0 16px 30px -8px rgba(0, 0, 0, 0.6); font-weight: 700; }
  .show { grid-template-columns: auto minmax(0, 1fr); justify-items: start; align-items: start; }
  .show .say { gap: 8px; }
  .show .say p { margin-top: 4px; }
  .show .btns { margin-top: 6px; }
  .title { font-size: 21px; font-weight: 800; line-height: 1.2; text-align: left; overflow-wrap: anywhere; }
  .meta { font-size: 14px; opacity: 0.75; }
  .show :global(.stars) { --star-off: rgba(255, 255, 255, 0.25); }
  .se { font-size: 17px; font-weight: 650; margin-top: -4px; }
  .words { padding: 0 15px 15px; }
  .wide { display: grid; grid-template-columns: minmax(0, 1fr) clamp(310px, 30%, 420px); }
  .wide .body { min-height: 430px; gap: 24px; padding: 34px 40px 30px; }
  .wide .say p { font-size: 18px; line-height: 1.55; }
  .wide .poster { width: clamp(180px, 24cqw, 230px); }
  .wide .show { align-items: center; gap: 34px; justify-content: center; grid-template-columns: auto minmax(0, 560px); }
  .wide .title { font-size: 28px; }
  .beside { position: relative; min-width: 0; }
  .hold { position: absolute; inset: 0; display: flex; flex-direction: column; }
  .foot { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
  .menu { display: grid; padding-bottom: 6px; }
  .row { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 10px; border-radius: var(--radius); font-size: 16px; text-align: left; }
  .bad { color: var(--bad); }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.06); } }
  @media (max-width: 420px) { .poster { width: 104px; } .show { gap: 14px; } }
</style>
