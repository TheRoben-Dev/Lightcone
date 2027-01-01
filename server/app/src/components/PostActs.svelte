<script lang="ts">
  // Like, comment and link, and who liked it: under every post.
  import { app } from '../lib/store.svelte';
  import { copyText } from '../lib/clips.svelte';
  import { isReview, type Talked } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import ClipLike from './ClipLike.svelte';
  import Icon from './Icon.svelte';

  let { of, oncomments }: { of: Talked; oncomments: () => void } = $props();
  const others = $derived(of.likes - (of.liked ? 1 : 0) - of.likers.length);
  async function link() {
    const url = location.origin + (isReview(of) ? `/social/review/${of.id}` : of.url);
    if (await copyText(url)) app.notify(isReview(of) ? 'Link copied. It opens for anyone who can see your page.' : of.private ? 'Link copied. Only you can open it while the clip is private.' : 'Link copied. It opens for anyone signed in here.', 'good');
    else app.notify(url);
  }
</script>

<div class="acts">
  <ClipLike clip={of} />
  <button class="btn ghost" onclick={oncomments} aria-label="Comments"><Icon name="comment" size={21} /><span class="n">{of.comments || ''}</span></button>
  {#if !tv.on}<button class="btn ghost" onclick={link} aria-label="Copy link" title="Copy link"><Icon name="link" size={20} /></button>{/if}
</div>
{#if of.liked || of.likers.length}
  <p transition:fold class="dim likes"><span>Liked by</span> {#if of.liked}<b>you</b>{/if}{#each of.likers as n, i}{i > 0 || of.liked ? ', ' : ''}<b translate="no">{n}</b>{/each}{#if others > 0}<span translate="no"> +{others}</span>{/if}</p>
{/if}

<style>
  .acts { display: flex; gap: 2px; padding: 4px 5px 0; }
  .acts .btn { padding: 0 10px; gap: 7px; }
  .n { font-variant-numeric: tabular-nums; min-width: 1ch; text-align: left; }
  .likes { margin: 0; padding: 0 15px; font-size: 13.5px; }
  .likes b { color: var(--text); font-weight: 600; }
</style>
