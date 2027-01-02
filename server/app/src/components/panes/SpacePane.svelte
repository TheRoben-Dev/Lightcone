<script lang="ts">
  // Free up space: everything on the server by size, to shrink instead of delete, and the queue of what is being shrunk.
  import { onMount } from 'svelte';
  import { appear, flow, fold } from '../../lib/motion';
  import { app } from '../../lib/store.svelte';
  import { pollApi, type SpaceDisk, type SpaceTitle } from '../../lib/notices.svelte';
  import { isOpen, shrink, span, type ShrinkJob } from '../../lib/shrink.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Cover from '../Cover.svelte';
  import Icon from '../Icon.svelte';
  import MoveList from '../MoveList.svelte';
  import MoveSheet from '../MoveSheet.svelte';
  import ShrinkSheet from '../ShrinkSheet.svelte';
  import SpaceFacts from '../SpaceFacts.svelte';

  const MOST = 50;
  let titles = $state.raw<SpaceTitle[] | null>(null);
  let disks = $state.raw<SpaceDisk[]>([]);
  let scanning = $state<number | null>(null);
  let trouble = $state('');
  let picked = $state<string[]>([]);
  let asking = $state(false);
  let moving = $state(false);
  let q = $state('');
  let sort = $state<'size' | 'never' | 'last'>('size');
  let shown = $state(40);
  let all = $state(false);

  const load = () => pollApi.space().then((r) => { titles = r.titles; disks = r.disks; scanning = r.scanning ?? null; trouble = ''; }, (e) => { if (!titles) trouble = (e as Error).message; });
  onMount(() => {
    void load();
    let timer: ReturnType<typeof setTimeout>, gone = false, done = -1;
    // A scan adds titles one by one: the list follows it.
    const follow = setInterval(() => { if (scanning != null && !document.hidden) void load(); }, 20000);
    const look = async () => {
      try {
        if (!document.hidden) await shrink.refresh();
        const n = shrink.now?.jobs.filter((j) => j.state === 'done').length ?? 0;
        if (done >= 0 && n > done) setTimeout(load, 8000);   // Jellyfin looks at the new file first
        done = n;
      } catch {
        /* the next one */
      }
      if (!gone) timer = setTimeout(look, shrink.busy ? 3000 : 15000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); clearInterval(follow); };
  });

  // Which disk or share to look at; null for all.
  let on = $state<string | null>(null);
  const used = $derived(disks.filter((d) => titles?.some((t) => t.folders?.some((f) => d.folders.includes(f)))));
  const disk = $derived(used.length > 1 ? used.find((d) => d.path === on) : undefined);
  const words = $derived(q.trim().toLowerCase());
  const rows = $derived.by(() => {
    let l = (titles ?? []).filter((t) => !words || t.title.toLowerCase().includes(words));
    if (disk) l = l.filter((t) => t.folders?.some((f) => disk.folders.includes(f)));
    if (sort === 'never') l = l.filter((t) => !t.people);
    if (sort === 'last') l = l.filter((t) => t.people).sort((a, b) => (a.last ?? '').localeCompare(b.last ?? ''));
    return l;
  });
  const size = $derived((titles ?? []).filter((t) => picked.includes(t.id)).reduce((n, t) => n + t.size, 0));
  const tap = (id: string) => {
    if (picked.includes(id)) picked = picked.filter((i) => i !== id);
    else if (picked.length >= MOST) app.notify(`Pick at most ${MOST} titles.`, 'error');
    else picked = [...picked, id];
  };

  const now = $derived(shrink.now);
  const open = $derived((now?.jobs ?? []).filter(isOpen));
  const ended = $derived((now?.jobs ?? []).filter((j) => !isOpen(j)).reverse());
  const active = $derived(open.find((j) => j.state !== 'queued'));
  const waiting = $derived(open.filter((j) => j.state === 'queued'));
  const says = (j: ShrinkJob) =>
    now?.paused ? 'Paused'
    : now?.steppedAside ? 'Waiting while someone’s stream is being converted'
    : j.state === 'waiting' ? 'Ready. It’s swapped in once nobody is watching it.'
    : j.state === 'checking' ? 'Checking the copy'
    : j.state === 'swapping' ? 'Putting it in place'
    : 'Converting';
  const after = (j: ShrinkJob) =>
    j.state === 'done' ? `${fmtBytes(j.before)} → ${fmtBytes(j.after ?? 0)}` : j.state === 'cancelled' ? 'Cancelled' : (j.error ?? '');
  async function run(what: () => Promise<void>) {
    try {
      await what();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const stopAll = () => confirm('Stop shrinking and empty the queue? Files that are done stay small.') && run(() => shrink.cancel());
</script>

{#snippet name(j: ShrinkJob)}<span><span translate="no">{j.title}{#if j.part}{` · ${j.part}`}{/if}</span></span>{/snippet}

<div class="sp">
  <p class="dim lead">Make movies and shows smaller instead of deleting them, or move them to another disk or the NAS. The server works through them one at a time and keeps out of the way of anyone watching.</p>

  {#if open.length || ended.length}
    <h3 transition:fold>Queue</h3>
    <div transition:fold class="group panel">
      {#if open.length}
        <div transition:fold class="now">
          <div class="top">
            <span class="stext">
              {#if active}{@render name(active)}<span class="dim small"><span>{says(active)}</span>{#if active.left && !now?.paused && !now?.steppedAside}<span class="dot">{`About ${span(active.left)} left`}</span>{/if}</span>
              {:else}<span>{now?.paused ? 'Paused' : 'Starting…'}</span>{/if}
            </span>
            {#if active}<b class="pct">{Math.round((active.progress ?? 0) * 100)}%</b>{/if}
          </div>
          <div class="bar" role="progressbar" aria-label="Progress" aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.round((active?.progress ?? 0) * 100)}><i style="transform: scaleX({active?.progress ?? 0})"></i></div>
          {#if now?.slow}<p transition:fold class="dim small">H.265 doesn’t work on this server’s graphics chip, so the processor does it. That is slow.</p>{/if}
          <div class="acts">
            <span class="dim small">{#if waiting.length}<span>{waiting.length === 1 ? '1 more in the queue' : `${waiting.length} more in the queue`}</span>{#if now?.left && !now.paused}<span class="dot">{`About ${span(now.left)} in all`}</span>{/if}{/if}</span>
            <button class="btn ghost small" onclick={() => run(() => shrink.pause(!now?.paused))}><Icon name={now?.paused ? 'play' : 'pause'} size={16} />{now?.paused ? 'Resume' : 'Pause'}</button>
            <button class="btn ghost small" onclick={stopAll}><Icon name="x" size={16} />Stop all</button>
          </div>
        </div>
        {#each waiting.slice(0, all ? undefined : 3) as j (j.id)}
          <div transition:fold class="srow">
            <span class="stext">{@render name(j)}<span class="dim small">{`${fmtBytes(j.before)} → about ${fmtBytes(j.expected)}`}</span></span>
            <button class="btn ghost small" aria-label="Take it out of the queue" onclick={() => run(() => shrink.cancel([j.id]))}><Icon name="x" size={16} /></button>
          </div>
        {/each}
      {/if}
      {#each ended.slice(0, all ? undefined : 3) as j (j.id)}
        <div transition:fold class="srow">
          <span class="ico" class:good={j.state === 'done'} class:bad={j.state === 'failed'}><Icon name={j.state === 'done' ? 'check' : j.state === 'failed' ? 'x' : 'minus'} size={18} /></span>
          <span class="stext">{@render name(j)}<span class="dim small">{after(j)}</span></span>
          {#if j.state === 'done'}<span class="freed small">{`Freed ${fmtBytes(j.before - (j.after ?? 0))}`}</span>{/if}
        </div>
      {/each}
      {#if waiting.length > 3 || ended.length > 3}<button transition:fold class="srow more" onclick={() => (all = !all)}>{all ? 'Show less' : 'Show all'}</button>{/if}
      {#if ended.length}<button transition:fold class="srow more" onclick={() => run(shrink.clear)}>Clear what’s finished</button>{/if}
    </div>
  {/if}

  <MoveList ondone={load} />

  <h3>What takes up room</h3>
  {#if disks.length || now?.freed}
    <p in:appear class="dim disks small">{#each disks as d (d.path)}<span><span translate="no">{d.path}</span>{': '}<span>{d.online ? `${fmtBytes(d.free)} free of ${fmtBytes(d.total)}` : 'not connected right now'}</span></span>{/each}{#if now?.freed}<b>{`${fmtBytes(now.freed)} saved by shrinking so far`}</b>{/if}</p>
  {/if}
  {#if scanning != null}<p transition:fold class="scan" role="status"><Icon name="refresh" size={16} /><span>{`The libraries are being scanned${scanning >= 1 ? ` (${Math.floor(scanning)}%)` : ''}. Until that’s done, titles and episodes can be missing here and sizes are too small.`}</span></p>{/if}
  <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search movies and shows" aria-label="Search movies and shows" autocomplete="off" spellcheck="false" bind:value={q} /></label>
  <div class="chips" role="radiogroup" aria-label="Order">
    {#each [['size', 'Largest'], ['never', 'Never watched'], ['last', 'Longest since watched']] as const as [id, label]}<button class="chip" role="radio" aria-checked={sort === id} class:on={sort === id} onclick={() => { sort = id; shown = 40; }}>{label}</button>{/each}
  </div>
  {#if used.length > 1}
    <div in:appear class="chips" role="radiogroup" aria-label="Where it is stored">
      <button class="chip" role="radio" aria-checked={!disk} class:on={!disk} onclick={() => { on = null; shown = 40; }}>Everywhere</button>
      {#each used as d (d.path)}<button class="chip" role="radio" aria-checked={disk === d} class:on={disk === d} onclick={() => { on = d.path; shown = 40; }}><Icon name={d.network ? 'wifi' : 'disk'} size={15} /><span translate="no">{d.path}</span></button>{/each}
    </div>
  {/if}
  {#if trouble}<p in:appear class="dim">{trouble}</p>
  {:else if !titles}<p in:appear class="dim">Adding up sizes and views. This can take a moment.</p>
  {:else if !rows.length}<p in:appear class="dim">Nothing here.</p>{/if}
  <div class="rows" use:flow>
    {#each rows.slice(0, shown) as t (t.id)}
      <button class="row" class:on={picked.includes(t.id)} role="checkbox" aria-checked={picked.includes(t.id)} onclick={() => tap(t.id)}>
        <span class="pic">{#if t.poster}<Cover src={t.poster} />{/if}</span>
        <span class="txt"><span class="t" translate="no">{t.title}</span><SpaceFacts {t} plain />{#if t.folders?.length}<span class="where dim" translate="no">{t.folders.join(', ')}</span>{/if}</span>
        <span class="tick"><Icon name="check" size={16} stroke={3} /></span>
      </button>
    {/each}
  </div>
  {#if rows.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 40)}>Show more</button>{/if}

  {#if picked.length}
    <div transition:fold class="send panel">
      <span><b>{picked.length === 1 ? '1 title' : `${picked.length} titles`}</b><span class="dim">{fmtBytes(size)}</span></span>
      <button class="btn ghost" onclick={() => (picked = [])}>Clear</button>
      <button class="btn" onclick={() => (moving = true)}><Icon name="move" size={18} />Move…</button>
      <button class="btn primary" onclick={() => (asking = true)}><Icon name="shrink" size={18} />Shrink…</button>
    </div>
  {/if}
</div>

<MoveSheet ids={picked} open={moving} onclose={() => (moving = false)} onstart={() => { picked = []; scrollTo({ top: 0, behavior: 'smooth' }); }} />
<ShrinkSheet ids={picked} open={asking} onclose={() => (asking = false)} onstart={() => { picked = []; scrollTo({ top: 0, behavior: 'smooth' }); }} />

<style>
  p { line-height: 1.45; }
  .lead { margin: 0 2px 16px; }
  .now { display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; padding: 14px 16px; }
  .top { display: flex; align-items: center; gap: 12px; }
  .pct { flex: none; font-variant-numeric: tabular-nums; }
  .bar { height: 6px; border-radius: 3px; overflow: hidden; background: var(--panel-hi); }
  .bar i { display: block; height: 100%; background: var(--accent); transform-origin: left; transition: transform 0.6s linear; }
  .acts { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
  .acts > span { flex: 1 1 100%; }
  @media (min-width: 560px) { .acts > span { flex: 1; } }
  .acts .btn:first-of-type { margin-left: -12px; }
  @media (min-width: 560px) { .acts .btn:first-of-type { margin-left: 0; } }
  .dot::before { content: '·'; margin: 0 5px; }
  .good { color: var(--accent-text); }
  .bad { color: var(--bad); }
  .freed { flex: none; font-weight: 650; color: var(--accent-text); }
  .stext .small { white-space: normal; }
  .srow.more { justify-content: center; min-height: 48px; font-weight: 600; font-size: 14px; }
  .disks { display: flex; flex-wrap: wrap; gap: 2px 16px; margin: 0 2px 12px; }
  .disks b { color: var(--accent-text); }
  .scan { display: flex; gap: 10px; margin: 0 2px 12px; font-size: 14px; }
  .scan :global(svg) { flex: none; margin-top: 2px; }
  .find { position: relative; display: block; color: var(--dim); margin-bottom: 12px; }
  .find :global(svg) { position: absolute; left: 13px; top: 15px; }
  .find .input { padding-left: 40px; color: var(--text); background: var(--panel-hi); }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
  .chip { min-height: 38px; padding: 0 14px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip { display: inline-flex; align-items: center; gap: 7px; overflow-wrap: anywhere; }
  .where { font-size: 13px; line-height: 1.4; overflow-wrap: anywhere; }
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
  .send { position: sticky; bottom: calc(12px + var(--tabbar, 0px)); z-index: 2; display: flex; align-items: center; gap: 8px; margin-top: 12px; padding: 12px 14px; box-shadow: 0 10px 30px rgba(0, 0, 0, 0.35); }
  .send > span { flex: 1; display: grid; }
  .send .dim { font-size: 13px; }
</style>
