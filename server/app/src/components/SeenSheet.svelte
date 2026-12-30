<script lang="ts">
  // "I've seen it", for a film Lightcone doesn't have (at the cinema, at a friend's place): pick the
  // day, and its ticket prints and asks for stars as if it had been watched here.
  import { fold } from '../lib/motion';
  import { api, type About } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { locale } from '../lib/i18n.svelte';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  const item = $derived(app.seeing);
  let release = $state('');
  let busy = $state(false);
  let picked = $state('');

  const pad = (n: number) => String(n).padStart(2, '0');
  const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
  const ago = (n: number) => { const d = new Date(); d.setDate(d.getDate() - n); return iso(d); };
  const show = (day: string) => new Date(day + 'T12:00:00').toLocaleDateString(locale(), { weekday: 'long', day: 'numeric', month: 'long', year: day.slice(0, 4) === ago(0).slice(0, 4) ? undefined : 'numeric' });

  // The day it opened is a good guess for a film seen at the cinema.
  $effect(() => {
    const i = app.seeing;
    release = '';
    picked = ago(0);
    if (i) api.item(i.id).then((p) => { if (app.seeing?.id === i.id) release = (p.database as About | undefined)?.releaseDate ?? ''; }).catch(() => {});
  });
  const days = $derived([
    { label: 'Today', day: ago(0) },
    { label: 'Yesterday', day: ago(1) },
    ...(release && release < ago(1) ? [{ label: 'The day it opened', day: release }] : []),
  ]);

  async function save(day: string) {
    if (!item || busy || !day) return;
    busy = true;
    try {
      // Today is now; another day is that evening.
      const when = day === ago(0) ? new Date() : new Date(day + 'T19:00:00');
      const r = await api.setWatched(item.id, true, when.toISOString());
      app.seeing = null;
      if (r.ticket || r.review) app.review = { item: r.item, ticket: r.ticket ?? null, rate: r.review };
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={!!item} onclose={() => (app.seeing = null)} title="When did you see it?">
  {#if item}
    <div transition:fold class="days">
      {#each days as d (d.label)}
        <button class="row" disabled={busy} onclick={() => { void save(d.day); }}>
          <Icon name="ticket" /><span>{d.label}</span><span class="dim" translate="no">{show(d.day)}</span>
        </button>
      {/each}
    </div>
    {#if !tv.on}
      <form transition:fold class="other" onsubmit={(e) => { e.preventDefault(); void save(picked); }}>
        <label class="dim">Another day <input type="date" class="date" bind:value={picked} max={ago(0)} required /></label>
        <button class="btn primary" disabled={busy || !picked}>Save</button>
      </form>
    {/if}
  {/if}
</Sheet>

<style>
  .days { display: flex; flex-direction: column; gap: 2px; }
  .row { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 12px; border-radius: var(--radius); font-size: 16px; font-weight: 500; text-align: left; transition: background-color 0.15s; }
  .row:hover, .row:active { background: var(--panel-hi); }
  .row :global(svg) { color: var(--accent-text); flex: none; }
  .row .dim { margin-left: auto; font-size: 14px; font-weight: 400; text-align: right; }
  .other { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-top: 8px; padding: 12px 12px 4px; border-top: 1px solid var(--line); }
  .other label { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; font-size: 14px; }
  .date { min-height: 44px; padding: 0 10px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); color: var(--text); font-size: 16px; }
</style>
