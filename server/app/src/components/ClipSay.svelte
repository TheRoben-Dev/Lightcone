<script lang="ts">
  // The box to write a comment in. Always there under a clip or a review, so saying something is one tap.
  import { app } from '../lib/store.svelte';
  import type { ClipComment } from '../lib/clips.svelte';
  import { socialApi, talk, type Person, type Talked } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let { clip, onchange, size = 32 }: { clip: Talked; onchange?: (c: never) => void; size?: number } = $props();
  let text = $state('');
  let busy = $state(false);
  let box = $state<HTMLTextAreaElement | null>(null);
  export const focus = () => box?.focus();
  /** The comment this will answer. */
  let answer = $state.raw<ClipComment | null>(null);
  export function reply(to: ClipComment) {
    answer = to;
    box?.focus();
  }

  // ---- naming someone: two letters after an @ find them
  let found = $state.raw<Person[]>([]);
  let at = $state(0);
  let timer = 0;
  const naming = () => box?.value.slice(0, box.selectionStart).match(/(?:^|[^\w@.])@([\p{L}\d._-]{2,})$/u)?.[1];
  function look() {
    clearTimeout(timer);
    const q = naming();
    if (!q) return void (found = []);
    timer = window.setTimeout(async () => {
      const got = await socialApi.find(q).catch(() => []);
      if (naming() === q) { found = got.slice(0, 5); at = 0; }
    }, 150);
  }
  function name(p: Person) {
    const q = naming();
    if (!q || !box) return;
    const end = box.selectionStart, start = end - q.length;
    text = `${text.slice(0, start)}${p.username} ${text.slice(end).replace(/^ /, '')}`;
    found = [];
    const to = start + p.username.length + 1;
    setTimeout(() => { box?.focus(); box?.setSelectionRange(to, to); });
  }
  function key(e: KeyboardEvent) {
    if (found.length && !e.isComposing) {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); at = (at + (e.key === 'ArrowDown' ? 1 : found.length - 1)) % found.length; return; }
      if (e.key === 'Enter' || e.key === 'Tab') { e.preventDefault(); return name(found[at]); }
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); found = []; return; }
    }
    if (e.key === 'Escape' && answer) { e.preventDefault(); e.stopPropagation(); answer = null; return; }
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && matchMedia('(hover: hover)').matches) void say(e);
  }

  let of = '';
  const id = $derived('episode' in clip ? clip.episode : clip.id);
  $effect(() => { if (of && of !== id) { text = ''; answer = null; found = []; } of = id; });

  async function say(e: Event) {
    e.preventDefault();
    if (!text.trim() || busy) return;
    busy = true;
    try {
      const c = await talk.say(clip, text, answer?.id);
      text = '';
      answer = null;
      found = [];
      talk.put(c);
      onchange?.(c as never);
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  /** The box grows with what is written. */
  function fit(el: HTMLTextAreaElement, _: string) {
    const go = () => {
      if (!el.value) return void (el.style.height = '');
      el.style.height = 'auto';
      el.style.height = `${Math.min(130, el.scrollHeight)}px`;
    };
    go();
    return { update: go };
  }
</script>

{#if found.length}
  <div transition:fold class="names" role="listbox" aria-label="People">
    {#each found as p, i (p.id)}<button class:at={i === at} role="option" aria-selected={i === at} onpointerdown={(e) => e.preventDefault()} onclick={() => name(p)}><Avatar account={p} size={26} /><span translate="no"><b>{p.name}</b> <span class="dim">{p.username}</span></span></button>{/each}
  </div>
{/if}
{#if answer}<div transition:fold class="ans dim"><span>Answering <b translate="no">{answer.by.name}</b></span><button onclick={() => (answer = null)} aria-label="Cancel"><Icon name="x" size={15} /></button></div>{/if}
<form onsubmit={say}>
  {#if app.account}<Avatar account={app.account} {size} />{/if}
  <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
  <div class="box" onclick={focus}>
    <textarea bind:this={box} rows="1" maxlength="1000" placeholder={answer ? 'Write an answer' : 'Write a comment'} aria-label="Write a comment" bind:value={text} use:fit={text}
      oninput={look} onblur={() => setTimeout(() => (found = []), 150)} onkeydown={key}></textarea>
    {#if text.trim()}<button transition:fold class="send" disabled={busy} aria-label="Send" title="Send"><Icon name="send" size={17} /></button>{/if}
  </div>
</form>

<style>
  .names { display: grid; margin: 0 0 8px 41px; padding: 5px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); }
  .names button { display: flex; align-items: center; gap: 9px; min-height: 40px; padding: 0 8px; border-radius: calc(var(--radius) * 0.7); text-align: left; font-size: 14.5px; }
  .names .at { background: color-mix(in srgb, var(--accent) 20%, transparent); }
  @media (hover: hover) { .names button:hover { background: rgba(var(--text-rgb), 0.08); } }
  .ans { display: flex; align-items: center; justify-content: space-between; margin: 0 0 4px 41px; padding-left: 15px; font-size: 13px; }
  .ans b { color: var(--text); }
  .ans button { display: grid; place-items: center; width: 34px; height: 30px; }
  form { display: flex; align-items: flex-end; gap: 9px; }
  form :global(.av) { margin-bottom: calc((42px - var(--s)) / 2); }
  .box { flex: 1; min-width: 0; display: flex; align-items: flex-end; min-height: 42px; border-radius: min(21px, calc(var(--radius) * 2.1)); background: var(--panel-hi); border: 1px solid transparent; cursor: text; transition: border-color 0.2s; }
  .box:focus-within { border-color: var(--accent); }
  textarea { flex: 1; min-width: 0; height: 40px; padding: 9px 15px; border: 0; background: none; outline: none; font: inherit; font-size: 16px; line-height: 22px; color: inherit; resize: none; }
  textarea::placeholder { color: var(--dim); }
  .send { flex: none; display: grid; place-items: center; width: 34px; height: 34px; margin: 3px; border-radius: min(17px, calc(var(--radius) * 1.7)); background: var(--accent); color: var(--on-accent); }
  .send:active { transform: scale(0.92); }
  .send:disabled { opacity: 0.45; }
  @media (hover: none) { .send { position: relative; } .send::after { content: ''; position: absolute; inset: -6px; } }
</style>
