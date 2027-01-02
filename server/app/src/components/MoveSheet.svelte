<script lang="ts">
  // Where to: the library folders of the same kind, with the room on each. One title, or several picked in Free up space.
  import { app } from '../lib/store.svelte';
  import { appear, fold } from '../lib/motion';
  import { moves, type MovePlan } from '../lib/moves.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { ids, open, onclose, onstart }: { /** Jellyfin's ids. */ ids: string[]; open: boolean; onclose: () => void; onstart?: () => void } = $props();
  let plan = $state.raw<MovePlan | null>(null);
  let to = $state<{ movie?: string; show?: string }>({});
  let trouble = $state('');
  let error = $state('');
  let busy = $state(false);

  $effect(() => {
    if (!open) return;
    plan = null;
    to = {};
    trouble = error = '';
    moves.plan(ids).then((r) => (plan = r), (e) => (trouble = (e as Error).message));
  });
  const can = $derived((plan?.titles ?? []).filter((t) => !t.why));
  const cannot = $derived((plan?.titles ?? []).filter((t) => t.why));
  const groups = $derived.by(() => (['movie', 'show'] as const).map((kind) => {
    const titles = can.filter((t) => t.kind === kind);
    const places = (plan?.places ?? []).filter((p) => p.kind === kind).map((p) => {
      const coming = titles.filter((t) => t.from.some((f) => f !== p.path));
      const size = coming.reduce((n, t) => n + t.size, 0);
      const no = !coming.length ? (titles.length === 1 ? 'It’s here now' : 'They’re here now') : !p.writable ? 'Lightcone may not write here' : p.free != null && p.free < size ? 'Not enough room' : '';
      return { ...p, no, here: !coming.length };
    });
    return { kind, titles, places };
  }).filter((g) => g.titles.length));
  const shut = $derived(groups.some((g) => g.places.some((p) => !p.writable && !p.here)));
  const ready = $derived(groups.length > 0 && groups.every((g) => to[g.kind] || g.places.every((p) => p.here)) && groups.some((g) => to[g.kind]));
  const size = $derived(can.reduce((n, t) => n + t.size, 0));

  async function go(e: Event) {
    e.preventDefault();
    if (!ready) return;
    busy = true;
    error = '';
    try {
      const picked = groups.filter((g) => to[g.kind]).flatMap((g) => g.titles.map((t) => t.id));
      const left = await moves.start(picked, to);
      app.notify(left.length ? `Moving the rest. ${left[0]}${left.length > 1 ? ` And ${left.length - 1} more.` : ''}` : 'Moving. Follow it in Settings, under Files.', left.length ? 'error' : 'good');
      onstart?.();
      onclose();
    } catch (err) {
      error = (err as Error).message;
    } finally {
      busy = false;
    }
  }
</script>

<Sheet {open} {onclose} title="Move to another folder" wide>
  <form class="box" onsubmit={go}>
    {#if trouble}<p in:appear class="dim">{trouble}</p>
    {:else if !plan}<p in:appear class="dim">Looking at the files and the folders…</p>
    {:else if !plan.titles.length}<p in:appear class="dim">This title isn’t on the server any more.</p>
    {:else}
      <p in:appear class="lead">{#if plan.titles.length === 1}<b translate="no">{plan.titles[0].name}</b>{:else}<b>{plan.titles.length} titles</b>{/if}{#if can.length}<span class="dim">{fmtBytes(size)}</span>{/if}</p>
      {#if cannot.length}
        <ul in:appear class="notes dim">{#each cannot as t (t.id)}<li><span translate="no">{t.name}</span>{': '}<span>{t.why}</span></li>{/each}</ul>
      {/if}
      {#each groups as g (g.kind)}
        {#if groups.length > 1}<h4>{g.kind === 'movie' ? 'Movies to' : 'Shows to'}</h4>{/if}
        {#if g.places.length < 2}<p class="dim">{`There’s only one folder for ${g.kind === 'movie' ? 'movies' : 'TV shows'}. Add another one in Settings, under Libraries.`}</p>{/if}
        <div in:appear class="opts" role="radiogroup" aria-label="Where to">
          {#each g.places as p (p.path)}
            <button type="button" class="opt" class:on={to[g.kind] === p.path} role="radio" aria-checked={to[g.kind] === p.path} disabled={!!p.no} onclick={() => (to = { ...to, [g.kind]: p.path })}>
              <span class="ico"><Icon name={p.network ? 'wifi' : 'disk'} size={18} /></span>
              <span class="l"><b translate="no">{p.path}</b><span class="dim">{p.no || (p.network ? 'On the NAS or network' : 'On this server')}</span></span>
              {#if p.free != null}<span class="r dim">{`${fmtBytes(p.free)} free`}</span>{/if}
            </button>
          {/each}
        </div>
      {/each}
      {#if shut}<p in:appear class="dim small">Settings › Storage says why Lightcone can’t write in a folder, and how to change that.</p>{/if}
      {#if can.length}
        <ul in:appear class="notes">
          <li>Subtitles and everything else in its folder go along. What everyone has watched, ratings, reviews and lists stay with it.</li>
          <li>Every file is copied and checked before the original is deleted. It waits while someone is watching.</li>
        </ul>
        <button class="btn primary" disabled={!ready || busy}><Icon name="move" size={18} />{busy ? 'Starting…' : 'Move'}</button>
      {/if}
      {#if error}<p transition:fold class="err" role="alert">{error}</p>{/if}
    {/if}
  </form>
</Sheet>

<style>
  .box { min-height: 200px; display: flex; flex-direction: column; gap: 14px; padding: 0 2px 4px; }
  p, h4 { margin: 0; line-height: 1.45; }
  .lead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 2px 10px; }
  .lead b { font-size: 17px; }
  .opts { display: grid; gap: 8px; }
  .opt { display: flex; align-items: center; gap: 14px; min-height: 64px; padding: 10px 16px; border-radius: var(--radius); background: var(--panel-hi); box-shadow: inset 0 0 0 1px var(--line); text-align: left; transition: background-color 0.2s, box-shadow 0.2s; }
  .opt.on { background: color-mix(in srgb, var(--accent) 16%, var(--panel-hi)); box-shadow: inset 0 0 0 2px var(--accent); }
  .opt:disabled { opacity: 0.55; }
  .l { flex: 1; min-width: 0; display: grid; gap: 2px; overflow-wrap: anywhere; }
  .r { flex: none; }
  .opt .dim, .small { font-size: 13px; }
  .notes { margin: 0; padding: 0 0 0 18px; display: grid; gap: 6px; font-size: 14px; line-height: 1.45; }
  .btn.primary { align-self: flex-start; }
  .err { color: var(--bad); font-size: 14px; }
</style>
