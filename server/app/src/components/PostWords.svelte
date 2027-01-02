<script lang="ts">
  // Under a post on narrow screens: the latest comments, all of them a tap away, and the box.
  import { isReview, isScene, social, type Talked } from '../lib/social.svelte';
  import { flow, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import ClipBubble from './ClipBubble.svelte';
  import ClipSay from './ClipSay.svelte';

  let { of, oncomments }: { of: Talked; oncomments: () => void } = $props();
  const hid = $derived((isReview(of) || isScene(of)) && social.covered(of));
</script>

{#if hid && of.comments}<p transition:fold class="dim hush">The comments may give something away too. They show with the {isScene(of) ? 'scene' : 'review'}.</p>{/if}
{#if !hid && of.comments > of.lately.length}<button transition:fold class="dim more" onclick={oncomments}>View all {of.comments} comments</button>{/if}
<div class="lately" use:flow>
  {#each hid ? [] : of.lately as x (x.id)}<button class="line" onclick={oncomments}><ClipBubble comment={x} size={30} /></button>{/each}
</div>
{#if !tv.on}<div class="say"><ClipSay clip={of} size={30} /></div>{/if}

<style>
  .more { min-height: 34px; margin-top: 4px; font-size: 13.5px; font-weight: 600; }
  .hush { margin: 6px 0 2px; font-size: 13.5px; line-height: 1.4; }
  .lately { display: grid; }
  .line { display: flex; align-items: flex-start; gap: 9px; width: 100%; padding: 5px 0; text-align: left; }
  .line :global(p) { display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .say { margin-top: 10px; }
</style>
