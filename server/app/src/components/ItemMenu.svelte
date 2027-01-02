<script lang="ts">
  import { fold } from '../lib/motion';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';
  import { menu } from '../lib/menu.svelte';
  import { play, toggleWatched, toggleWatchlist, openItem, resetProgress, leaveContinue, requestTitle, shuffleShow, seenElsewhere, writeReview } from '../lib/actions';
  import { app, itemPath } from '../lib/store.svelte';
  import { requests } from '../lib/requests.svelte';
  import { tv } from '../lib/tv';

  import { watching } from '../lib/watching.svelte';
  import { moveAnime } from '../lib/anime';

  const item = $derived(menu.item);
  // Asked for already: a vote, instead of asking once more.
  const wish = $derived(item?.source === 'tmdb' && item.request === 'open' ? requests.open.find((r) => 'tmdb:' + r.id === item.id) : undefined);
  $effect(() => { if (item?.source === 'tmdb' && item.request === 'open') void requests.load(); });
  async function vote(r: NonNullable<typeof wish>) {
    if (await requests.vote(r.id, r.title, !r.mine) && !r.mine) app.notify(`You voted for “${r.title}”`, 'good');
    app.dirty++;
  }
  async function move(id: string, to: boolean) {
    menu.close();
    try {
      await moveAnime(id, to);
      app.notify(to ? 'Moved to Anime' : 'Moved out of Anime', 'good');
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  $effect(() => { if (item && !watching.mine) void watching.load(); });
  const resumable = $derived(!!item?.position && !item.watched);

  // First what was chosen: closing takes the title with it.
  function run(fn: () => void) {
    fn();
    menu.close();
  }
</script>

<Sheet raw open={!!item} onclose={() => menu.close()} title={item?.kind === 'episode' ? `${item?.parentTitle} · ${item?.title}` : item?.title}>
  {#if item}
    <div transition:fold class="list">
      {#if item.playable}
        <button transition:fold class="row" onclick={() => run(() => play(item))}><Icon name="play" /><span>{resumable ? 'Resume' : 'Play'}</span></button>
        {#if resumable}
          <button transition:fold class="row" onclick={() => run(() => play(item, true))}><Icon name="replay" /><span>Play from the start</span></button>
        {/if}
      {/if}
      {#if app.route.params.id !== item.id}<button transition:fold class="row" onclick={() => run(() => openItem(item))}><Icon name="info" /><span>Details</span></button>{/if}
      {#if item.source === 'tmdb' && item.request !== 'open'}
        <button transition:fold class="row" onclick={() => run(() => requestTitle(item.id, item.title))}><Icon name="bell" /><span>Request</span></button>
      {:else if wish}
        <button transition:fold class="row" onclick={() => { const r = wish; run(() => vote(r)); }}><Icon name={wish.mine ? 'check' : 'send'} /><span>{wish.mine ? 'Take your vote back' : 'Vote for it'}</span></button>
      {/if}
      {#if item.source === 'tmdb' && item.kind === 'movie' && (item.watched || (item.year ?? 9999) <= new Date().getFullYear())}
        <button transition:fold class="row" onclick={() => run(() => seenElsewhere(item))}><Icon name={item.watched ? 'ticket' : 'check'} /><span>{item.watched ? 'Open its ticket' : 'I’ve seen it'}</span></button>
      {/if}
      {#if item.kind === 'episode' && item.parentId}
        <button transition:fold class="row" onclick={() => run(() => app.navigate(itemPath(item.parentId!)))}><Icon name="tv" /><span>Go to show</span></button>
      {/if}
      {#if item.kind !== 'collection' && !item.notInLibrary}
        <button transition:fold class="row" onclick={() => run(() => toggleWatched(item))}><Icon name={item.watched ? 'eye' : 'check'} /><span>{item.watched ? 'Mark unwatched' : 'Mark watched'}</span></button>
      {/if}
      {#if !item.notInLibrary && (resumable || (item.kind === 'show' && item.started && !item.watched))}
        <button transition:fold class="row" onclick={() => run(() => resetProgress(item))}><Icon name="replay" /><span>Reset progress</span></button>
      {/if}
      {#if item.continuing}
        <button transition:fold class="row" onclick={() => run(() => leaveContinue(item))}><Icon name="x" /><span>Remove from Continue watching</span></button>
      {/if}
      {#if (item.kind === 'movie' || item.kind === 'show') && !item.notInLibrary && !tv.on}
        <button transition:fold class="row" onclick={() => run(() => writeReview(item))}><Icon name="star" /><span>Write a review</span></button>
      {/if}
      {#if (item.kind === 'movie' || item.kind === 'show') && !tv.on}
        <button transition:fold class="row" onclick={() => run(() => (app.sending = item))}><Icon name="plane" /><span>Send to a friend</span></button>
      {/if}
      {#if item.playable || (item.kind === 'show' && !item.notInLibrary)}
        <button transition:fold class="row" onclick={() => run(() => (app.partying = { item }))}><Icon name="people" /><span>Watch together</span></button>
      {/if}
      {#if watching.mine?.on && (item.playable || item.kind === 'show') && !item.notInLibrary}
        {@const off = watching.hides(item)}
        <button transition:fold class="row" onclick={() => run(() => void watching.hide(item, !off))}><Icon name="eye" /><span>{off ? 'Let friends see you watching it' : 'Don’t show friends I’m watching it'}</span></button>
      {/if}
      {#if item.kind === 'movie' || item.kind === 'show'}
        <button transition:fold class="row" onclick={() => run(() => toggleWatchlist(item))}>
          <Icon name={item.onWatchlist ? 'bookmark-fill' : 'bookmark'} /><span>{item.onWatchlist ? 'Remove from watchlist' : 'Add to watchlist'}</span>
        </button>
      {/if}
      {#if (item.kind === 'movie' || item.kind === 'show') && !item.notInLibrary}
        {#if item.kind === 'show'}<button transition:fold class="row" onclick={() => run(() => shuffleShow(item))}><Icon name="shuffle" /><span>Shuffle episodes</span></button>{/if}
        <button transition:fold class="row" onclick={() => run(() => (app.collecting = item))}><Icon name="collection" /><span>Collections…</span></button>
      {/if}
      {#if app.isAdmin && (item.kind === 'movie' || item.kind === 'show') && !item.notInLibrary}
        <button transition:fold class="row" onclick={() => move(item.id, !item.anime)}><Icon name="anime" /><span>{item.anime ? 'Not anime' : 'Move to Anime'}</span></button>
      {/if}
    </div>
  {/if}
</Sheet>

<style>
  .list {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .row {
    display: flex;
    align-items: center;
    gap: 14px;
    min-height: 52px;
    padding: 0 12px;
    border-radius: var(--radius);
    font-size: 16px;
    font-weight: 500;
    text-align: left;
    transition: background-color 0.15s;
  }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.07); } }
  .row:active {
    background: var(--panel-hi);
  }
  .row :global(svg) {
    color: var(--accent-text);
  }
</style>
