<script lang="ts">
  // Like, comment and link, and who liked it: under every post.
  import { app } from '../lib/store.svelte';
  import { copyText, type Clip } from '../lib/clips.svelte';
  import { isReview, isScene, type Review, type Scene } from '../lib/social.svelte';
  import { awards } from '../lib/awards.svelte';
  import { fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import AwardRow from './AwardRow.svelte';
  import ClipLike from './ClipLike.svelte';
  import Icon from './Icon.svelte';

  let { of, oncomments }: { of: Clip | Review | Scene; oncomments: () => void } = $props();
  const others = $derived(of.likes - (of.liked ? 1 : 0) - of.likers.length);
  const about = $derived((isReview(of) ? 'review:' : isScene(of) ? 'scene:' : 'clip:') + of.id);
  async function link() {
    const url = location.origin + (isReview(of) ? `/social/review/${of.id}` : isScene(of) ? `/social/scene/${of.id}` : of.url);
    if (await copyText(url)) app.notify(isReview(of) || isScene(of) ? 'Link copied. It opens for anyone who can see your page.' : of.private ? 'Link copied. Only you can open it while it’s private.' : 'Link copied. It opens for anyone signed in here.', 'good');
    else app.notify(url);
  }
</script>

<div class="acts">
  <ClipLike clip={of} />
  <button class="btn ghost" onclick={oncomments} aria-label="Comments"><Icon name="comment" size={21} /><span class="n">{of.comments || ''}</span></button>
  {#if !tv.on && !of.mine && of.by.username}<button class="btn ghost" onclick={() => (awards.on = { about, to: of.by.name, mine: false, given: awards.of(about, of.awards) })} aria-label="Give an award" title="Give an award"><Icon name="award" size={21} /></button>{/if}
  {#if !tv.on}<button class="btn ghost" onclick={link} aria-label="Copy link" title="Copy link"><Icon name="link" size={20} /></button>{/if}
</div>
<div class="medals"><AwardRow {about} given={of.awards} to={of.by.name} mine={of.mine} /></div>
{#if of.liked || of.likers.length}
  <p transition:fold class="dim likes"><span>Liked by</span> {#if of.liked}<b>you</b>{/if}{#each of.likers as n, i}{i > 0 || of.liked ? ', ' : ''}<b translate="no">{n}</b>{/each}{#if others > 0}<span translate="no"> +{others}</span>{/if}</p>
{/if}

<style>
  .acts { display: flex; gap: 2px; padding: 4px 5px 0; }
  .acts .btn { padding: 0 10px; gap: 7px; }
  .n { font-variant-numeric: tabular-nums; min-width: 1ch; text-align: left; }
  .medals:not(:empty) { padding: 2px 15px 6px; }
  .likes { margin: 0; padding: 0 15px; font-size: 13.5px; }
  .likes b { color: var(--text); font-weight: 600; }
</style>
