<script lang="ts">
  // What people say about a clip, newest first, with the box to write in on top (above the keyboard on phones).
  import { app } from '../lib/store.svelte';
  import { clipView as v, clipsApi, ago, type Clip, type ClipComment } from '../lib/clips.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let { clip, onchange }: { clip: Clip; onchange?: (c: Clip) => void } = $props();
  let list = $state<ClipComment[] | null>(null);
  let error = $state('');
  let text = $state('');
  let busy = $state(false);

  async function load() {
    try {
      list = await clipsApi.comments(clip.id);
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  let shown = '';
  $effect(() => {
    const now = `${clip.id} ${clip.comments}`;
    if (now === shown) return;
    if (clip.id !== shown.split(' ')[0]) { list = null; text = ''; }
    shown = now;
    load();
  });
  function took(c: Clip) {
    v.put(c);
    onchange?.(c);
  }
  async function say(e: Event) {
    e.preventDefault();
    if (!text.trim() || busy) return;
    busy = true;
    try {
      const c = await clipsApi.comment(clip.id, text);
      text = '';
      took(c);
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function drop(x: ClipComment) {
    if (!confirm('Delete this comment?')) return;
    try {
      took(await clipsApi.uncomment(clip.id, x.id));
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  /** The box grows with what is written. */
  function size(el: HTMLTextAreaElement, _: string) {
    const fit = () => { el.style.height = 'auto'; el.style.height = `${Math.min(140, el.scrollHeight + 2)}px`; };
    fit();
    return { update: fit };
  }
</script>

<form onsubmit={say}>
  {#if app.account}<Avatar account={app.account} size={36} />{/if}
  <textarea class="input" rows="1" maxlength="1000" placeholder="Write a comment" aria-label="Write a comment" bind:value={text} use:size={text}
    onkeydown={(e) => { if (e.key === 'Enter' && !e.shiftKey && matchMedia('(hover: hover)').matches) say(e); }}></textarea>
  <button class="btn primary round" disabled={!text.trim() || busy} aria-label="Send"><Icon name="send" size={19} /></button>
</form>

{#if error && !list}
  <p in:appear class="dim note">{error}</p>
{:else if list && !list.length}
  <p in:appear class="dim note">{clip.private ? 'No comments. Only you can see this clip.' : 'No comments yet.'}</p>
{:else if list}
  <ul in:appear use:flow>
    {#each list as x (x.id)}
      <li>
        <Avatar account={x.by as never} size={36} />
        <div class="c">
          <p class="who"><b translate="no">{x.by.name}</b> <span class="dim">{ago(x.at)}</span></p>
          <p class="text" translate="no">{x.text}</p>
        </div>
        {#if x.canDelete}<button transition:fold class="btn round ghost" onclick={() => drop(x)} aria-label="Delete this comment" title="Delete this comment"><Icon name="trash" size={17} /></button>{/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  form { display: flex; align-items: flex-end; gap: 10px; }
  form :global(.av) { margin-bottom: 4px; }
  textarea { flex: 1; min-width: 0; min-height: 44px; padding: 10px 14px; font-size: 16px; line-height: 1.4; resize: none; }
  .btn:disabled { opacity: 0.35; }
  ul { list-style: none; margin: 14px 0 0; padding: 0; }
  li { display: flex; align-items: flex-start; gap: 12px; padding: 8px 0; }
  .c { flex: 1; min-width: 0; }
  p { margin: 0; }
  .who { font-size: 14px; }
  .who .dim { font-size: 13px; margin-left: 4px; }
  .text { margin-top: 2px; font-size: 15px; line-height: 1.45; white-space: pre-wrap; overflow-wrap: anywhere; }
  li .btn { margin: -3px 0; color: var(--dim); }
  .note { padding: 18px 4px 6px; font-size: 14.5px; }
</style>
