<script lang="ts">
  // One comment: who, a bubble with what they said, the awards it got, and when.
  import { ago, type ClipComment } from '../lib/clips.svelte';
  import { awards } from '../lib/awards.svelte';
  import { openPerson } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import Avatar from './Avatar.svelte';
  import AwardRow from './AwardRow.svelte';
  import Said from './Said.svelte';

  let { comment, ondelete, onreply, answers, link = false, size = 32 }: { /** The name opens their page. Not inside another button. */ link?: boolean; comment: ClipComment; ondelete?: () => void; onreply?: () => void; /** Who this answers, when that isn't the comment above. */ answers?: string; size?: number } = $props();
</script>

{#if link && comment.by.username}<button class="face" onclick={() => openPerson(comment.by)} tabindex="-1" aria-hidden="true"><Avatar account={comment.by} {size} /></button>{:else}<Avatar account={comment.by} {size} />{/if}
<div class="c">
  <div class="bubble" class:mine={comment.mine}>
    {#if link && comment.by.username}<button class="name" onclick={() => openPerson(comment.by)} translate="no">{comment.by.name}</button>{:else}<b translate="no">{comment.by.name}</b>{/if}
    {#if answers}<span class="to dim"><span>to</span> <span translate="no">{answers}</span></span>{/if}
    <p translate="no"><Said text={comment.text} mentions={comment.mentions} {link} /></p>
  </div>
  <span class="aw"><AwardRow about={comment.about} given={comment.awards} to={comment.by.name} mine={comment.mine} size={22} quiet={!link} /></span>
  <div class="under dim"><span>{ago(comment.at)}</span>
    {#if link && !tv.on}
      {#if onreply}<button onclick={onreply}>Reply</button>{/if}
      {#if !comment.mine && comment.by.username}<button onclick={() => (awards.on = { about: comment.about, to: comment.by.name, mine: false, given: awards.of(comment.about, comment.awards) })}>Award</button>{/if}
    {/if}
    {#if comment.canDelete && ondelete}<button class="del" onclick={ondelete} aria-label="Delete this comment">Delete</button>{/if}
  </div>
</div>

<style>
  .face { flex: none; align-self: flex-start; border-radius: 50%; }
  .c { flex: 1; min-width: 0; display: grid; justify-items: start; }
  .bubble { max-width: 100%; padding: 8px 13px 9px; border-radius: 4px var(--radius-lg) var(--radius-lg) var(--radius-lg); background: var(--panel-hi); }
  .bubble.mine { background: color-mix(in srgb, var(--accent) 17%, var(--panel-hi)); }
  b, .name { display: inline-block; font-weight: 700; font-size: 13.5px; line-height: 1.35; }
  .to { margin-left: 4px; font-size: 13px; }
  p { margin: 1px 0 0; font-size: 15px; line-height: 1.42; white-space: pre-wrap; overflow-wrap: anywhere; }
  .aw:not(:empty) { padding: 5px 0 0 10px; }
  .under { display: flex; flex-wrap: wrap; gap: 4px 14px; white-space: nowrap; padding: 4px 13px 0; font-size: 12.5px; }
  .under button { position: relative; font-weight: 600; color: var(--dim); }
  .under button::after { content: ''; position: absolute; inset: -10px -7px; }
  @media (hover: hover) { .under button:hover { color: var(--text); } .under .del:hover { color: var(--bad); } }
</style>
