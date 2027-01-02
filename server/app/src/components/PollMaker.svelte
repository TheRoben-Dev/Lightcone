<script lang="ts">
  // An admin picks titles to ask everyone about: each with the room it takes and how much it is watched.
  import { app } from '../lib/store.svelte';
  import { notices, pollApi, type SpaceDisk, type SpaceTitle } from '../lib/notices.svelte';
  import { ballot } from '../lib/places';
  import { appear, flow, fold } from '../lib/motion';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';
  import SpaceFacts from './SpaceFacts.svelte';

  const MOST = 12;
  let titles = $state.raw<SpaceTitle[] | null>(null);
  let disks = $state.raw<SpaceDisk[]>([]);
  let trouble = $state('');
  let picked = $state<string[]>([]);
  let q = $state('');
  let sort = $state<'size' | 'never' | 'last'>('size');
  let message = $state('');
  let days = $state(7);
  let shown = $state(40);
  let busy = $state(false);

  $effect(() => {
    if (!notices.asking) return;
    picked = [];
    message = '';
    q = '';
    shown = 40;
    trouble = '';
    pollApi.space().then((r) => { titles = r.titles; disks = r.disks; }).catch((e) => (trouble = (e as Error).message));
  });
  const words = $derived(q.trim().toLowerCase());
  const rows = $derived.by(() => {
    let l = (titles ?? []).filter((t) => !words || t.title.toLowerCase().includes(words));
    if (sort === 'never') l = l.filter((t) => !t.people);
    // Sizes come sorted already.
    if (sort === 'last') l = l.filter((t) => t.people).sort((a, b) => (a.last ?? '').localeCompare(b.last ?? ''));
    return l;
  });
  const size = $derived((titles ?? []).filter((t) => picked.includes(t.id)).reduce((n, t) => n + t.size, 0));
  const tap = (id: string) => {
    if (picked.includes(id)) picked = picked.filter((i) => i !== id);
    else if (picked.length >= MOST) app.notify(`Pick at most ${MOST} titles.`, 'error');
    else picked = [...picked, id];
  };
  async function send() {
    busy = true;
    try {
      notices.put(await pollApi.ask(picked, message, days));
      notices.asking = false;
      app.notify('Sent to everyone.', 'good');
      app.navigate(ballot.path);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={notices.asking} onclose={() => (notices.asking = false)} title="Ask what to remove" wide>
  <div class="box">
    <p class="dim lead">Everyone gets a notification and ticks what they can do without. Nothing is deleted by voting.</p>
    {#if disks.length}<p in:appear class="dim disks">{#each disks as d (d.path)}<span><span translate="no">{d.path}</span>{': '}<span>{d.online ? `${fmtBytes(d.free)} free of ${fmtBytes(d.total)}` : 'not connected right now'}</span></span>{/each}</p>{/if}
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search movies and shows" aria-label="Search movies and shows" autocomplete="off" spellcheck="false" bind:value={q} /></label>
    <div class="chips" role="radiogroup" aria-label="Order">
      {#each [['size', 'Largest'], ['never', 'Never watched'], ['last', 'Longest since watched']] as const as [id, label]}<button class="chip" role="radio" aria-checked={sort === id} class:on={sort === id} onclick={() => { sort = id; shown = 40; }}>{label}</button>{/each}
    </div>
    {#if trouble}<p in:appear class="dim">{trouble}</p>
    {:else if !titles}<p in:appear class="dim">Adding up sizes and views. This can take a moment.</p>
    {:else if !rows.length}<p in:appear class="dim">Nothing here.</p>{/if}
    <div class="rows" use:flow>
      {#each rows.slice(0, shown) as t (t.id)}
        <button class="row" class:on={picked.includes(t.id)} role="checkbox" aria-checked={picked.includes(t.id)} onclick={() => tap(t.id)}>
          <span class="pic">{#if t.poster}<Cover src={t.poster} />{/if}</span>
          <span class="txt"><span class="t" translate="no">{t.title}</span><SpaceFacts {t} /></span>
          <span class="tick"><Icon name="check" size={16} stroke={3} /></span>
        </button>
      {/each}
    </div>
    {#if rows.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 40)}>Show more</button>{/if}
  </div>
  {#if picked.length}
    <div transition:fold class="send">
      <input class="input" maxlength="300" placeholder="Say something about it. Optional." aria-label="Message" bind:value={message} />
      <div class="chips" role="radiogroup" aria-label="Open for">
        {#each [[1, '1 day'], [3, '3 days'], [7, '1 week'], [14, '2 weeks']] as const as [d, label]}<button class="chip" role="radio" aria-checked={days === d} class:on={days === d} onclick={() => (days = d)}>{label}</button>{/each}
      </div>
      <div class="go"><span><b>{picked.length === 1 ? '1 title' : `${picked.length} titles`}</b><span class="dim">{fmtBytes(size)}</span></span><button class="btn primary" disabled={busy} onclick={send}>Send to everyone</button></div>
    </div>
  {/if}
</Sheet>

<style>
  .box { min-height: min(56vh, 480px); display: flex; flex-direction: column; gap: 12px; }
  p { margin: 0 2px; line-height: 1.45; }
  .disks { display: flex; flex-wrap: wrap; gap: 2px 16px; font-size: 13px; }
  .find { position: relative; display: block; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 13px; top: 15px; }
  .find .input { padding-left: 40px; color: var(--text); background: var(--panel-hi); }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; }
  .chip { min-height: 38px; padding: 0 14px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .rows { display: grid; gap: 4px; }
  .row { display: flex; align-items: center; gap: 12px; width: 100%; padding: 7px 8px; border-radius: var(--radius); text-align: left; transition: background-color 0.18s; }
  .row.on { background: color-mix(in srgb, var(--accent) 14%, transparent); }
  @media (hover: hover) { .row:not(.on):hover { background: rgba(var(--text-rgb), 0.06); } }
  .pic { flex: none; width: 42px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 1px; }
  .t { font-weight: 650; font-size: 15px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .tick { flex: none; display: grid; place-items: center; width: 26px; height: 26px; border-radius: 8px; color: transparent; box-shadow: inset 0 0 0 1.5px var(--line); transition: background-color 0.18s, color 0.18s; }
  .on .tick { background: var(--accent); color: var(--on-accent); box-shadow: none; }
  .send { position: sticky; bottom: -18px; z-index: 1; display: grid; gap: 10px; margin: 12px 0 -18px; padding: 12px 0 18px; background: var(--panel); border-top: 1px solid var(--line); }
  .go { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
  .go > span { display: grid; }
  .go .dim { font-size: 13px; }
</style>
