<script lang="ts">
  // What people say about a clip or a review. As a list it has the newest first and the box on top, above a phone's
  // keyboard. As a panel (`chat`) it reads downwards, scrolls by itself and has the box at the bottom.
  import { app } from '../lib/store.svelte';
  import type { ClipComment } from '../lib/clips.svelte';
  import { isEpisode, isReview, isScene, social, talk as about, type Talked } from '../lib/social.svelte';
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

  const id = $derived(isEpisode(clip) ? clip.episode : clip.id);
  async function load(now: string) {
    try {
      const got = await about.comments(clip);
      if (now !== id) return;
      list = got;
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  let of = '', shown = '';
  $effect(() => {
    const now = `${id} ${clip.comments} ${clip.lately.at(-1)?.id}`;
    if (now === shown) return;
    shown = now;
    // The clip carries its latest comments, which is all of them for most.
    const all = clip.comments <= clip.lately.length;
    if (all || id !== of) list = all || chat ? [...clip.lately].reverse() : null;
    of = id;
    if (!all) load(id);
  });
  const hid = $derived((isReview(clip) || isScene(clip)) && social.covered(clip));
  /** Answers stand under the comment that started it, oldest first. One whose start is gone stands by itself. */
  const rows = $derived.by(() => {
    const all = [...(list ?? [])].reverse(), byId = new Map(all.map((x) => [x.id, x]));
    const start = (x: ClipComment) => { let y = x; for (let i = 0; y.to && byId.has(y.to) && i < 1000; i++) y = byId.get(y.to)!; return y.id; };
    const under = new Map<string, ClipComment[]>();
    for (const x of all) { const s = start(x); if (s !== x.id) under.set(s, [...(under.get(s) ?? []), x]); }
    const first = all.filter((x) => start(x) === x.id);
    return (chat ? first : first.reverse()).flatMap((x) => [{ x, deep: false, to: undefined as string | undefined }, ...(under.get(x.id) ?? []).map((r) => ({ x: r, deep: true, to: r.to === x.id ? undefined : byId.get(r.to!)?.by.name }))]);
  });
  const newest = $derived(list?.[0]?.id);

  // A panel stays at its newest comment, once there is something to scroll past.
  let last: string | undefined;
  $effect(() => {
    const now = newest;
    if (!chat || !scroller) return;
    const added = last !== undefined && now !== last;
    // An answer may stand further up: then that is where to look.
    const at = added && rows.at(-1)?.x.id !== now ? scroller.querySelector(`[data-c="${now}"]`) : null;
    if (at) at.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    else if (added || rows.length > 2) scroller.scrollTo({ top: scroller.scrollHeight, behavior: added ? 'smooth' : 'auto' });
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
  {#if hid && clip.comments && (isReview(clip) || isScene(clip))}
    <div in:appear class="dim note"><Icon name="eye" size={26} stroke={1.5} /><p>The comments may give something away too.</p><button class="btn" onclick={() => social.uncover(clip.id)}>Show them</button></div>
  {:else if error && !rows.length}
    <p in:appear class="dim note">{error}</p>
  {:else if rows.length}
    <ul in:appear use:flow>
      {#each rows as { x, deep, to } (x.id)}<li class:deep data-c={x.id}><ClipBubble comment={x} link size={deep ? 26 : 32} answers={to} onreply={() => say?.reply(x)} ondelete={() => drop(x)} /></li>{/each}
    </ul>
  {:else if list}
    <div in:appear class="dim note"><Icon name="comment" size={26} stroke={1.5} /><p>{'private' in clip && clip.private ? 'No comments. Only you can see this.' : 'No comments yet.'}</p></div>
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
  .deep { margin-left: 22px; padding-left: 14px; border-left: 2px solid color-mix(in srgb, var(--line) 80%, transparent); }
  .note { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; flex: 1; padding: 18px 12px; font-size: 14px; text-align: center; }
  .note p { margin: 0; }
</style>
