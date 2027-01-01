<script lang="ts">
  // What people say about a clip or a review. As a list it has the newest first and the box on top, above a phone's
  // keyboard. As a panel (`chat`) it reads downwards, scrolls by itself and has the box at the bottom.
  import { app } from '../lib/store.svelte';
  import type { ClipComment } from '../lib/clips.svelte';
  import { isReview, social, talk as about, type Talked } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import { appear, flow } from '../lib/motion';
  import type { Snippet } from 'svelte';
  import ClipBubble from './ClipBubble.svelte';
  import ClipSay from './ClipSay.svelte';
  import Icon from './Icon.svelte';

  let { clip, onchange, chat = false, top, foot }: { clip: Talked; onchange?: (c: never) => void; chat?: boolean; /** Stays above the comments. */ top?: Snippet; /** Stays between the comments and the box. */ foot?: Snippet } = $props();
  let list = $state<ClipComment[] | null>(null);
  let error = $state('');
  let say = $state<ReturnType<typeof ClipSay> | null>(null);
  let scroller = $state<HTMLElement | null>(null);
  export const focus = () => say?.focus();

  async function load(id: string) {
    try {
      const got = await about.comments(clip);
      if (id !== clip.id) return;
      list = got;
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  let of = '', shown = '';
  $effect(() => {
    const now = `${clip.id} ${clip.comments} ${clip.lately.at(-1)?.id}`;
    if (now === shown) return;
    shown = now;
    // The clip carries its latest comments, which is all of them for most.
    const all = clip.comments <= clip.lately.length;
    if (all || clip.id !== of) list = all || chat ? [...clip.lately].reverse() : null;
    of = clip.id;
    if (!all) load(clip.id);
  });
  const hid = $derived(isReview(clip) && social.covered(clip));
  const rows = $derived(chat ? [...(list ?? [])].reverse() : list ?? []);

  // A panel stays at its newest comment, once there is something to scroll past.
  let last: string | undefined;
  $effect(() => {
    const now = rows.at(-1)?.id;
    if (!chat || !scroller) return;
    const added = last !== undefined && now !== last;
    if (added || rows.length > 2) scroller.scrollTo({ top: scroller.scrollHeight, behavior: added ? 'smooth' : 'auto' });
    last = now ?? '';
  });

  async function drop(x: ClipComment) {
    if (!confirm('Delete this comment?')) return;
    try {
      const c = await about.unsay(clip, x.id);
      about.put(c);
      onchange?.(c as never);
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
</script>

{#snippet talk()}
  {#if hid && clip.comments}
    <div in:appear class="dim note"><Icon name="eye" size={26} stroke={1.5} /><p>The comments may give something away too.</p><button class="btn" onclick={() => social.uncover(clip.id)}>Show them</button></div>
  {:else if error && !rows.length}
    <p in:appear class="dim note">{error}</p>
  {:else if rows.length}
    <ul in:appear use:flow>
      {#each rows as x (x.id)}<li><ClipBubble comment={x} link ondelete={() => drop(x)} /></li>{/each}
    </ul>
  {:else if list}
    <div in:appear class="dim note"><Icon name="comment" size={26} stroke={1.5} /><p>{!isReview(clip) && clip.private ? 'No comments. Only you can see this clip.' : 'No comments yet.'}</p></div>
  {/if}
{/snippet}

{#if chat}
  <div class="chat">
    {@render top?.()}
    <div class="roll" bind:this={scroller}>{@render talk()}</div>
    {@render foot?.()}
    {#if !tv.on}<div class="say"><ClipSay bind:this={say} {clip} {onchange} /></div>{/if}
  </div>
{:else}
  <ClipSay bind:this={say} {clip} {onchange} size={34} />
  <div class="under">{@render talk()}</div>
{/if}

<style>
  .chat { display: flex; flex-direction: column; flex: 1; min-height: 0; }
  .roll { flex: 1; min-height: 0; display: flex; flex-direction: column; overflow-y: auto; scrollbar-width: thin; scrollbar-gutter: auto; padding: 6px 14px; mask-image: linear-gradient(transparent, #000 10px, #000 calc(100% - 10px), transparent); }
  .say { padding: 10px 12px 12px; }
  .under { margin-top: 14px; }
  ul { list-style: none; margin: 0; padding: 0; }
  li { display: flex; align-items: flex-start; gap: 9px; padding: 6px 0; }
  .note { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; flex: 1; padding: 18px 12px; font-size: 14px; text-align: center; }
  .note p { margin: 0; }
</style>
