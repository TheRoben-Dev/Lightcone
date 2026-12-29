<script lang="ts">
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';
  import { menu } from '../lib/menu.svelte';
  import { play, toggleWatched, toggleWatchlist, openItem, requestTitle } from '../lib/actions';
  import { app, itemPath } from '../lib/store.svelte';

  const item = $derived(menu.item);
  const resumable = $derived(!!item?.position && !item.watched);

  function run(fn: () => void) {
    menu.close();
    fn();
  }
</script>

<Sheet open={!!item} onclose={() => menu.close()} title={item?.kind === 'episode' ? `${item?.parentTitle} · ${item?.title}` : item?.title}>
  {#if item}
    <div class="list">
      {#if item.playable}
        <button class="row" onclick={() => run(() => play(item))}><Icon name="play" /><span>{resumable ? 'Resume' : 'Play'}</span></button>
        {#if resumable}
          <button class="row" onclick={() => run(() => play(item, true))}><Icon name="replay" /><span>Play from the start</span></button>
        {/if}
      {/if}
      <button class="row" onclick={() => run(() => openItem(item))}><Icon name="info" /><span>Details</span></button>
      {#if item.source === 'tmdb' && item.request !== 'open'}
        <button class="row" onclick={() => run(() => requestTitle(item.id, item.title))}><Icon name="bell" /><span>Request</span></button>
      {/if}
      {#if item.kind === 'episode' && item.parentId}
        <button class="row" onclick={() => run(() => app.navigate(itemPath(item.parentId!)))}><Icon name="tv" /><span>Go to show</span></button>
      {/if}
      {#if item.kind !== 'collection' && !item.notInLibrary}
        <button class="row" onclick={() => run(() => toggleWatched(item))}><Icon name={item.watched ? 'eye' : 'check'} /><span>{item.watched ? 'Mark unwatched' : 'Mark watched'}</span></button>
      {/if}
      {#if item.kind === 'movie' || item.kind === 'show'}
        <button class="row" onclick={() => run(() => toggleWatchlist(item))}>
          <Icon name={item.onWatchlist ? 'bookmark-fill' : 'bookmark'} /><span>{item.onWatchlist ? 'Remove from watchlist' : 'Add to watchlist'}</span>
        </button>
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
  .row:active {
    background: var(--panel-hi);
  }
  .row :global(svg) {
    color: var(--accent-text);
  }
</style>
