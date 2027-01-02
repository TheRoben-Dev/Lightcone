<script lang="ts">
  // "Something's wrong", from the player. The admins get it with the title, the time in it and how it was playing.
  import { fmtTime, post } from '../lib/api';
  import { PROBLEMS, type Problem } from '../lib/notices.svelte';
  import { app } from '../lib/store.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { open, onclose, id, title, at, first = null, playing }: {
    open: boolean; onclose: () => void; id: string; title: string;
    /** Where the film was when this opened; null when it never started. */ at: number | null;
    first?: Problem | null;
    playing: { mode?: string | null; audio?: string | null; subtitle?: string | null; error?: string | null };
  } = $props();
  let problem = $state<Problem | null>(null);
  let note = $state('');
  let busy = $state(false);
  $effect(() => {
    if (!open) return;
    problem = first;
    note = '';
  });

  async function send(e: Event) {
    e.preventDefault();
    if (!problem || busy) return;
    busy = true;
    try {
      await post('/api/reports', { id, problem, note, position: at, ...playing });
      app.notify('Thanks, it’s been reported.', 'good');
      onclose();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet {open} {onclose} title="What’s wrong?">
  <form onsubmit={send}>
    <p class="dim what"><span translate="no">{title}</span>{#if at != null}<span>at {fmtTime(at)}</span>{/if}</p>
    <div class="kinds" role="radiogroup" aria-label="What’s wrong?">
      {#each PROBLEMS as p (p.id)}
        <button type="button" class="kind" class:on={problem === p.id} role="radio" aria-checked={problem === p.id} onclick={() => (problem = p.id)}><Icon name={p.icon} size={19} /><span>{p.label}</span></button>
      {/each}
    </div>
    <textarea rows="2" maxlength="500" placeholder="Anything that helps to find it? Optional." aria-label="Note" bind:value={note}></textarea>
    <button class="btn primary" disabled={!problem || busy}>Send report</button>
    <p class="dim hint">It goes to the admins, with your name.</p>
  </form>
</Sheet>

<style>
  form { display: grid; gap: 14px; }
  .what { margin: -6px 4px 0; font-size: 14px; overflow-wrap: anywhere; }
  .what > span + span::before { content: '·'; margin: 0 6px; }
  .kinds { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
  .kind { display: flex; align-items: center; gap: 10px; min-height: 52px; padding: 8px 12px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid transparent; font-size: 14.5px; font-weight: 550; line-height: 1.25; text-align: left; transition: background-color 0.2s, border-color 0.2s; }
  .kind :global(svg) { flex: none; color: var(--accent-text); }
  .kind.on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 18%, var(--panel-hi)); }
  .kind:last-child:nth-child(odd) { grid-column: 1 / -1; }
  textarea { width: 100%; padding: 12px 14px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); outline: none; font-size: 16px; line-height: 1.45; resize: vertical; }
  textarea:focus { border-color: var(--accent); }
  .hint { margin: -4px 0 0; font-size: 13px; text-align: center; }
</style>
