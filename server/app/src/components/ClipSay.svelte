<script lang="ts">
  // The box to write a comment in. Always there under a clip or a review, so saying something is one tap.
  import { app } from '../lib/store.svelte';
  import { talk, type Talked } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let { clip, onchange, size = 32 }: { clip: Talked; onchange?: (c: never) => void; size?: number } = $props();
  let text = $state('');
  let busy = $state(false);
  let box = $state<HTMLTextAreaElement | null>(null);
  export const focus = () => box?.focus();

  let of = '';
  $effect(() => { if (of && of !== clip.id) text = ''; of = clip.id; });

  async function say(e: Event) {
    e.preventDefault();
    if (!text.trim() || busy) return;
    busy = true;
    try {
      const c = await talk.say(clip, text);
      text = '';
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

<form onsubmit={say}>
  {#if app.account}<Avatar account={app.account} {size} />{/if}
  <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
  <div class="box" onclick={focus}>
    <textarea bind:this={box} rows="1" maxlength="1000" placeholder="Write a comment" aria-label="Write a comment" bind:value={text} use:fit={text}
      onkeydown={(e) => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && matchMedia('(hover: hover)').matches) say(e); }}></textarea>
    {#if text.trim()}<button transition:fold class="send" disabled={busy} aria-label="Send" title="Send"><Icon name="send" size={17} /></button>{/if}
  </div>
</form>

<style>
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
