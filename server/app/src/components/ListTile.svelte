<script lang="ts">
  // A shared list: its newest covers fanned out, what it's called, and whose it is.
  import { app } from '../lib/store.svelte';
  import { listPath, type SharedList } from '../lib/social.svelte';
  import Cover from './Cover.svelte';

  let { list }: { list: SharedList } = $props();
</script>

<button class="tile panel" onclick={() => app.navigate(listPath(list.id))}>
  <span class="fan">
    {#each { length: 4 } as _, i}<span class="c" style="--i: {i}">{#if list.covers[i]}<Cover src={list.covers[i]} />{/if}</span>{/each}
  </span>
  <span class="t" translate="no">{list.name}</span>
  <span class="dim s"><span>{list.mine ? 'Yours' : ''}</span>{#if !list.mine}<span translate="no">{list.by.name}</span>{/if}<span>{list.count === 1 ? '1 title' : `${list.count} titles`}</span>{#if list.followers}<span>{list.followers === 1 ? '1 follower' : `${list.followers} followers`}</span>{/if}{#if !list.mine && (list.mayAdd || list.follows)}<span class="tag">{list.mayAdd ? 'You can add' : 'Following'}</span>{/if}</span>
</button>

<style>
  .tile { position: relative; display: grid; align-content: start; gap: 3px; width: 100%; padding: 14px 16px 14px; border-radius: var(--radius-lg); text-align: left; transition: background-color 0.2s; }
  @media (hover: hover) { .tile:hover { background: var(--panel-hi); } .tile:hover .c { translate: calc(var(--i) * 5px) 0; } }
  .tile:active { transform: scale(0.985); }
  .fan { display: flex; max-width: 250px; margin-bottom: 11px; }
  .c { flex: none; width: 37%; aspect-ratio: 2 / 3; margin-right: -16%; border-radius: 8px; overflow: hidden; background: color-mix(in srgb, var(--panel-hi) 80%, var(--text) 8%); box-shadow: 6px 0 14px -5px rgba(0, 0, 0, 0.55); z-index: calc(4 - var(--i)); transition: translate 0.3s var(--ease); }
  .t { font-size: 16.5px; font-weight: 700; line-height: 1.3; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { font-size: 13.5px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .s > span:not(:empty) ~ span::before { content: '·'; margin: 0 5px; }
  .tag { color: var(--accent-text); font-weight: 600; }
</style>
