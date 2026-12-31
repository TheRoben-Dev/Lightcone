<script lang="ts">
  // One comment: who, a bubble with what they said, and when.
  import { ago, type ClipComment } from '../lib/clips.svelte';
  import Avatar from './Avatar.svelte';

  let { comment, ondelete, size = 32 }: { comment: ClipComment; ondelete?: () => void; size?: number } = $props();
</script>

<Avatar account={comment.by as never} {size} />
<div class="c">
  <div class="bubble" class:mine={comment.mine}>
    <b translate="no">{comment.by.name}</b>
    <p translate="no">{comment.text}</p>
  </div>
  <div class="under dim"><span>{ago(comment.at)}</span>{#if comment.canDelete && ondelete}<button onclick={ondelete} aria-label="Delete this comment">Delete</button>{/if}</div>
</div>

<style>
  .c { flex: 1; min-width: 0; display: grid; justify-items: start; }
  .bubble { max-width: 100%; padding: 8px 13px 9px; border-radius: 4px var(--radius-lg) var(--radius-lg) var(--radius-lg); background: var(--panel-hi); }
  .bubble.mine { background: color-mix(in srgb, var(--accent) 17%, var(--panel-hi)); }
  b { display: block; font-size: 13.5px; line-height: 1.35; }
  p { margin: 1px 0 0; font-size: 15px; line-height: 1.42; white-space: pre-wrap; overflow-wrap: anywhere; }
  .under { display: flex; gap: 14px; padding: 4px 13px 0; font-size: 12.5px; }
  .under button { position: relative; font-weight: 600; color: var(--dim); }
  .under button::after { content: ''; position: absolute; inset: -10px -8px; }
  @media (hover: hover) { .under button:hover { color: var(--bad); } }
</style>
