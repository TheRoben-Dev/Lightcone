<script lang="ts">
  // One remembered film: its ticket, your stars, the day you saw it, and a note to yourself.
  import { fold } from '../lib/motion';
  import { onDestroy } from 'svelte';
  import { api, elsewhere, type Item, type Ticket } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { writeReview } from '../lib/actions';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';
  import GuessNote from './GuessNote.svelte';
  import Stars from './Stars.svelte';
  import TicketStub from './TicketStub.svelte';

  let { ticket, onclose, onsaved }: { ticket: Ticket; onclose: () => void; onsaved: (t: Ticket) => void } = $props();

  // svelte-ignore state_referenced_locally
  let note = $state(ticket.note ?? '');
  // svelte-ignore state_referenced_locally
  let saved = ticket.note ?? '';
  let status = $state('');
  let timer: ReturnType<typeof setTimeout> | undefined;

  const pad = (n: number) => String(n).padStart(2, '0');
  const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
  const day = $derived(iso(new Date(ticket.when)));

  async function save(b: { points?: number; note?: string; when?: string }) {
    try {
      onsaved(await api.saveMemory({ id: ticket.itemId, number: ticket.number, ...b }));
      return true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return false;
    }
  }
  async function saveNote() {
    clearTimeout(timer);
    const text = note.trim();
    if (text === saved.trim()) return;
    const before = saved;
    saved = text;
    status = 'Saving…';
    if (await save({ note: text })) status = 'Saved';
    else {
      saved = before;
      status = 'Not saved';
    }
  }
  function typed() {
    status = '';
    clearTimeout(timer);
    timer = setTimeout(saveNote, 900);
  }
  onDestroy(saveNote);

  async function review() {
    await saveNote();
    const t = ticket; // gone once this closes
    onclose();
    writeReview({ id: t.itemId, title: t.title, kind: 'movie' } as Item, t);
  }
  function go(path: string) {
    onclose();
    app.navigate(path);
  }
  function rate(n: number) {
    void save({ points: n });
  }
  // Only films Lightcone doesn't have: their ticket is all there is to undo. Asked twice, for the note's sake.
  let sure = $state(false);
  async function remove() {
    if (!sure) {
      sure = true;
      return;
    }
    clearTimeout(timer);
    saved = note.trim();
    try {
      await api.removeMemory(ticket);
      app.notify('Ticket removed', 'good');
      onclose();
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  function redate(e: Event) {
    const v = (e.currentTarget as HTMLInputElement).value;
    if (!v || v === day) return;
    const [y, m, d] = v.split('-').map(Number);
    const when = new Date(ticket.when);
    when.setFullYear(y, m - 1, d);
    void save({ when: when.toISOString() });
  }
</script>

<Sheet raw open={true} wide {onclose} title={ticket.title}>
  <div class="mem">
    <TicketStub {ticket} brief={app.size === 'compact'} />
    <div class="rate">
      <Stars value={ticket.points} size={30} onrate={rate} />
      {#if !tv.on}
        <label transition:fold class="day dim">Watched on <input type="date" class="date" value={day} max={iso(new Date())} onchange={redate} /></label>
      {/if}
    </div>
    <GuessNote id={ticket.itemId} />
    <div class="note">
      <textarea class="hand" rows="4" maxlength="1000" bind:value={note} oninput={typed} onblur={saveNote} aria-label="Your note"
        placeholder="Who were you with? What stuck with you?"></textarea>
      <span class="status" aria-live="polite">{status}</span>
    </div>
    <div class="actions">
      {#if ticket.inLibrary}
        <button transition:fold class="btn" onclick={() => go(`/play/${encodeURIComponent(ticket.itemId)}?start=0`)}><Icon name="replay" size={18} />Watch again</button>
      {/if}
      {#if ticket.inLibrary || elsewhere(ticket)}
        <button transition:fold class="btn" onclick={() => go(itemPath(ticket.itemId))}>Movie page</button>
      {/if}
      {#if elsewhere(ticket)}
        <button transition:fold class="btn ghost" onclick={remove}>{sure ? 'Remove for good?' : 'Remove'}</button>
      {/if}
      {#if !tv.on}<button class="btn" onclick={review}><Icon name="send" size={18} />Review</button>{/if}
      <button class="btn primary done" onclick={onclose}>Done</button>
    </div>
  </div>
</Sheet>

<style>
  .mem { display: flex; flex-direction: column; gap: 14px; padding: 4px; }
  .day { white-space: nowrap; }
  .rate { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 4px 16px; }
  .rate :global(.stars) { margin-left: -7px; }
  .day { display: inline-flex; align-items: center; gap: 8px; font-size: 14px; }
  .date { min-height: 40px; padding: 0 10px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); color: var(--text); font-size: 16px; }
  .note { position: relative; }
  /* A page of ruled paper to write on. */
  textarea {
    --rule: 28px;
    display: block;
    width: 100%;
    min-height: calc(var(--rule) * 4 + 16px);
    padding: 6px 16px 10px;
    border: 0;
    border-radius: 3px;
    outline: none;
    resize: vertical;
    font-size: 24px;
    line-height: var(--rule);
    color: #33261f;
    background: linear-gradient(transparent calc(var(--rule) - 1px), rgba(90, 70, 50, 0.2) 0) 0 6px / 100% var(--rule) local, #efe3c8;
    box-shadow: 0 5px 14px rgba(0, 0, 0, 0.3);
  }
  textarea::placeholder { color: rgba(51, 38, 31, 0.6); }
  textarea:focus { box-shadow: 0 0 0 2px var(--accent), 0 5px 14px rgba(0, 0, 0, 0.3); }
  :global(html[data-light='1']) textarea { color: var(--text); background-color: rgb(var(--panel-hi-rgb)); }
  .status { position: absolute; right: 12px; bottom: 7px; font-size: 12px; color: #6b5a4c; pointer-events: none; }
  .actions { display: flex; flex-wrap: wrap; gap: 10px; }
  .done { margin-left: auto; }
  @media (max-width: 480px) {
    .actions { gap: 8px; }
    .actions .btn { padding: 0 11px; font-size: 14px; }
    .actions .btn :global(svg) { display: none; }
  }
</style>
