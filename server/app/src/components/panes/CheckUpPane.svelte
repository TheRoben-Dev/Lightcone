<script lang="ts">
  // Library check-up: what the server found wrong with the files, and what it is looking at.
  import { onMount } from 'svelte';
  import { appear, flow, fold } from '../../lib/motion';
  import { app } from '../../lib/store.svelte';
  import { checkup, type CheckAsk, type CheckGroup, type CheckRow } from '../../lib/checkup.svelte';
  import Cover from '../Cover.svelte';
  import Icon from '../Icon.svelte';
  import Toggle from '../Toggle.svelte';

  let trouble = $state('');
  let tab = $state<CheckGroup | 'hidden'>('file');
  let shown = $state(40);
  let opened = $state('');
  let busy = $state(false);

  onMount(() => {
    let timer: ReturnType<typeof setTimeout>, gone = false, first = true;
    const look = async () => {
      try {
        if (first || !document.hidden) await (first ? checkup.load() : checkup.refresh());
        first = false;
        trouble = '';
      } catch (e) {
        if (!checkup.now) trouble = (e as Error).message;
      }
      if (!gone) timer = setTimeout(look, checkup.busy || !checkup.now?.ready ? 3000 : 15000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); };
  });

  const now = $derived(checkup.now);
  const num = (n: number) => n.toLocaleString();
  const tabs = $derived([
    { id: 'file' as const, label: 'Broken files' },
    { id: 'sound' as const, label: 'Sound' },
    { id: 'subs' as const, label: 'Subtitles' },
    { id: 'hidden' as const, label: 'Hidden' },
  ].map((t) => ({ ...t, n: (checkup.rows ?? []).filter((r) => (t.id === 'hidden' ? r.hidden : !r.hidden && r.group === t.id)).length })).filter((t) => t.id !== 'hidden' || t.n || tab === 'hidden'));
  const rows = $derived((checkup.rows ?? []).filter((r) => (tab === 'hidden' ? r.hidden : !r.hidden && r.group === tab)));
  const status = $derived(
    !now?.ready ? 'Reading the library…'
    : now.seen >= now.total ? 'Every file is checked'
    : !now.enabled ? 'Automatic checks are off'
    : now.waiting ? 'Waiting while someone is watching'
    : 'Checking the library',
  );
  const key = (r: CheckRow) => `${r.id} ${r.group} ${r.hidden}`;
  const says = (a: CheckAsk) =>
    a.state === 'queued' ? 'In the queue'
    : a.state === 'done' ? (a.bad === 0 ? 'It plays fine' : a.bad === 1 ? '1 file has a problem' : `${num(a.bad)} files have a problem`)
    : now?.waiting && a.full ? 'Waiting while someone is watching'
    : a.full ? (now?.now?.full ? `Checking all of it: ${Math.round(now.now.progress * 100)}%` : 'Checking all of it')
    : 'Checking';
  const sum = (r: CheckRow) => r.text ?? (r.kind === 'show' ? `Different problems in ${r.files} episodes` : `Different problems in ${r.files} files`);

  async function run(what: () => Promise<void>, done = '') {
    busy = true;
    try {
      await what();
      if (done) app.notify(done, 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  const pick = (id: string) => {
    const l = now?.languages ?? [];
    void run(() => checkup.set({ languages: l.includes(id) ? l.filter((x) => x !== id) : [...l, id] }));
  };
  const again = (r: CheckRow, full: boolean) => run(() => checkup.ask(r.id, { group: r.group, full }));
</script>

<div class="sp">
  <p class="dim lead">Finds files that won’t play before someone runs into them. It only looks: nothing is changed or deleted.</p>
  {#if trouble}<p in:appear class="dim">{trouble}</p>{/if}

  {#if now}
    <div in:appear class="group panel">
      <div class="now">
        <span class="stext">
          <span>{status}</span>
          {#if now.ready}<span class="dim small"><span>{`${num(now.seen)} of ${num(now.total)} files checked`}</span></span>{/if}
          {#if now.now && !now.now.full}<span class="dim small one" translate="no">{now.now.title}{#if now.now.part}{` · ${now.now.part}`}{/if}</span>{/if}
        </span>
        <button class="btn ghost small" disabled={busy || !now.ready} onclick={() => run(checkup.look, 'Looking for new and changed files.')}><Icon name="refresh" size={16} />Look for new files</button>
        {#if now.ready && now.seen < now.total}
          <div transition:fold class="bar" role="progressbar" aria-label="Progress" aria-valuemin="0" aria-valuemax={now.total} aria-valuenow={now.seen}><i style="transform: scaleX({now.seen / Math.max(1, now.total)})"></i></div>
        {/if}
      </div>
      {#each now.away as path (path)}
        <div transition:fold class="srow"><span class="ico bad"><Icon name="wifi" size={18} /></span><span class="wrap small">{`Can’t reach ${path}. Its files are checked once it’s back.`}</span></div>
      {/each}
    </div>

    {#if now.asks.length}
      <h3 transition:fold>Asked for</h3>
      <div transition:fold class="group panel">
        {#each now.asks as a (a.id)}
          <div transition:fold class="srow">
            <span class="ico" class:good={a.state === 'done' && !a.bad} class:bad={a.state === 'done' && a.bad > 0}><Icon name={a.state !== 'done' ? 'clock' : a.bad ? 'info' : 'check'} size={18} /></span>
            <span class="stext"><span translate="no">{a.title}</span><span class="dim small"><span>{says(a)}</span>{#if a.files > 1 && a.state === 'checking'}<span class="dot">{`${a.done} of ${a.files} files`}</span>{/if}</span></span>
            <button class="btn ghost small" aria-label="Take it off the list" title="Take it off the list" onclick={() => run(() => checkup.drop(a.id))}><Icon name="x" size={16} /></button>
          </div>
        {/each}
      </div>
    {/if}

    <h3>Problems</h3>
    <div class="chips" role="radiogroup" aria-label="Problems">
      {#each tabs as t (t.id)}<button class="chip" role="radio" aria-checked={tab === t.id} class:on={tab === t.id} onclick={() => { tab = t.id; shown = 40; opened = ''; }}><span>{t.label}</span>{#if t.n}<span class="n">{num(t.n)}</span>{/if}</button>{/each}
    </div>
    {#if tab === 'subs' && rows.length}<p in:appear class="dim small tip">To add subtitles, play the title and pick “Find subtitles online” in the subtitle menu.</p>{/if}
    {#if tab === 'sound'}<p in:appear class="dim small tip">{now.database ? 'Goes by how the tracks are labelled. A track with the wrong label isn’t noticed.' : 'Dubs are found once the movie database is connected in Settings, under Server.'}</p>{/if}
    {#if !rows.length}<p in:appear class="dim">{tab === 'hidden' ? 'Nothing is hidden.' : now.ready && now.seen >= now.total ? 'Nothing found here.' : 'Nothing found so far.'}</p>{/if}
    <div class="rows" use:flow>
      {#each rows.slice(0, shown) as r (key(r))}
        {@const on = opened === key(r)}
        <div class="item" class:on>
          <button class="row" aria-expanded={on} onclick={() => (opened = on ? '' : key(r))}>
            <span class="pic">{#if r.poster}<Cover src={r.poster} />{/if}</span>
            <span class="txt">
              <span class="t"><span translate="no">{r.title}</span>{#if r.year}<span class="dim y" translate="no">{r.year}</span>{/if}</span>
              <span class="small wrap">{sum(r)}</span>
              {#if r.text && r.files > 1}<span class="dim small">{r.kind === 'show' ? `${r.files} episodes` : `${r.files} files`}</span>{/if}
            </span>
            <span class="chev" class:on><Icon name="forward" size={16} /></span>
          </button>
          {#if on}
            <div transition:fold class="more">
              <ul>
                {#each r.items as i (i.id)}<li>{#if i.part}<b translate="no">{i.part}</b>{/if}{#if !r.text}<span class="wrap">{i.text}</span>{/if}<span class="dim file" translate="no">{i.file}</span></li>{/each}
              </ul>
              <div class="acts">
                {#if r.itemId}<button class="btn small" onclick={() => app.navigate(`/item/${encodeURIComponent(r.itemId!)}`)}><Icon name="film" size={16} />Open the title</button>{/if}
                <button class="btn ghost small" disabled={busy} onclick={() => again(r, false)}><Icon name="refresh" size={16} />Check again</button>
                {#if r.group === 'file'}<button class="btn ghost small" disabled={busy} onclick={() => again(r, true)}><Icon name="play" size={16} />Check all of it</button>{/if}
                <button class="btn ghost small" disabled={busy} onclick={() => run(() => checkup.hide(r.id, r.group, !r.hidden))}><Icon name={r.hidden ? 'eye' : 'x'} size={16} />{r.hidden ? 'Show again' : 'Hide'}</button>
              </div>
            </div>
          {/if}
        </div>
      {/each}
    </div>
    {#if rows.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 40)}>Show more</button>{/if}

    <h3>Settings</h3>
    <div class="group panel">
      <Toggle label="Check by itself" hint="New and changed files, a few seconds of each, while nobody is watching." checked={now.enabled} onchange={(v) => run(() => checkup.set({ enabled: v }))} />
      <div class="langs">
        <span class="stext"><span>Languages</span><span class="dim small">Subtitles in one of these are enough, and a dub in one of these is fine.</span></span>
        <div class="chips">
          {#each now.languages as id (id)}
            <button transition:fold class="chip on" disabled={busy || now.languages.length === 1} onclick={() => pick(id)}><span>{now.known.find((l) => l.id === id)?.name ?? id}</span>{#if now.languages.length > 1}<Icon name="x" size={14} />{/if}</button>
          {/each}
          <select class="chip" aria-label="Add a language" value="" disabled={busy} onchange={(e) => { const v = e.currentTarget.value; e.currentTarget.value = ''; if (v) pick(v); }}>
            <option value="">Add a language</option>
            {#each now.known.filter((l) => !now.languages.includes(l.id)) as l (l.id)}<option value={l.id}>{l.name}</option>{/each}
          </select>
        </div>
      </div>
    </div>
  {:else if !trouble}<p in:appear class="dim">Reading the library…</p>{/if}
</div>

<style>
  p { line-height: 1.45; }
  .lead { margin: 0 2px 16px; }
  .tip { margin: 0 2px 12px; }
  .now { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; padding: 14px 16px; }
  .now .stext { flex: 1 1 220px; }
  .one { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .bar { flex: 1 1 100%; height: 6px; border-radius: 3px; overflow: hidden; background: var(--panel-hi); }
  .bar i { display: block; height: 100%; background: var(--accent); transform-origin: left; transition: transform 0.6s linear; }
  .good { color: var(--accent-text); }
  .bad { color: var(--bad); }
  .dot::before { content: '·'; margin: 0 5px; }
  .wrap { overflow-wrap: anywhere; line-height: 1.4; }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
  .chip { display: inline-flex; align-items: center; gap: 7px; min-height: 38px; padding: 0 14px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); color: var(--text); font: inherit; font-size: 14px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .n { font-variant-numeric: tabular-nums; opacity: 0.75; }
  .rows { display: grid; gap: 4px; }
  .item { border-radius: var(--radius); transition: background-color 0.18s; }
  .item.on { background: rgba(var(--text-rgb), 0.05); }
  .row { display: flex; align-items: center; gap: 12px; width: 100%; padding: 7px 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.06); } }
  .pic { flex: none; width: 42px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .t { font-weight: 650; font-size: 15px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .y { font-weight: 400; font-size: 13px; margin-left: 7px; }
  .chev { flex: none; display: grid; color: var(--dim); transition: transform 0.22s; }
  .chev.on { transform: rotate(90deg); }
  .more { padding: 2px 12px 12px 62px; }
  ul { list-style: none; margin: 0 0 10px; padding: 0; display: grid; gap: 8px; max-height: 320px; overflow: auto; }
  li { display: grid; gap: 1px; font-size: 14px; }
  li b { font-weight: 600; }
  .file { font-size: 12.5px; overflow-wrap: anywhere; }
  .acts { display: flex; flex-wrap: wrap; gap: 6px; }
  .langs { display: grid; gap: 12px; padding: 14px 16px 4px; }
  @media (max-width: 560px) { .more { padding-left: 12px; } }
</style>
