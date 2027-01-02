<script lang="ts">
  // Intros and credits: how far the server is with listening to the episodes, and what it found in each show.
  import { onMount } from 'svelte';
  import { appear, flow, fold } from '../../lib/motion';
  import { get, post } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import Cover from '../Cover.svelte';
  import Icon from '../Icon.svelte';
  import Toggle from '../Toggle.svelte';

  interface Row { id: string; title: string; year?: number | null; itemId?: string | null; poster?: string | null; off: boolean; files: number; seen: number; intros: number; credits: number }
  interface State { enabled: boolean; ready: boolean; total: number; seen: number; waiting: boolean; now?: { title: string; part?: string | null } | null; rows: Row[] }

  let now = $state.raw<State | null>(null);
  let trouble = $state('');
  let shown = $state(40);
  let opened = $state('');
  let busy = $state(false);

  onMount(() => {
    let timer: ReturnType<typeof setTimeout>, gone = false;
    const look = async () => {
      try {
        if (!now || !document.hidden) now = await get<State>('/api/admin/intros');
        trouble = '';
      } catch (e) {
        if (!now) trouble = (e as Error).message;
      }
      if (!gone) timer = setTimeout(look, !now?.ready || now.now ? 4000 : 15000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); };
  });

  const num = (n: number) => n.toLocaleString();
  const status = $derived(
    !now?.ready ? 'Reading the library…'
    : !now.total ? 'There are no shows yet'
    : !now.enabled ? 'Turned off'
    : now.now && !now.waiting ? 'Listening to your shows'
    : now.seen >= now.total ? 'Every episode is done'
    : now.waiting ? 'Waiting while the server is busy or someone is watching'
    : 'Up to date. New files and files that can’t be read are tried again later',
  );
  const sum = (r: Row) =>
    r.off ? 'No skipping in this show'
    : !r.seen ? 'Not listened to yet'
    : !r.intros && !r.credits ? 'Nothing found'
    : [r.intros && `Intro in ${num(r.intros)}`, r.credits && `${r.intros ? 'credits' : 'Credits'} in ${num(r.credits)}`].filter(Boolean).join(', ') + ` of ${r.files === 1 ? '1 episode' : `${num(r.files)} episodes`}`;

  async function run(path: string, body: object, done = '') {
    busy = true;
    try {
      now = await post<State>(path, body);
      if (done) app.notify(done, 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<div class="sp">
  <p class="dim lead">Finds the title song and the end credits by comparing the sound of the episodes in a season, so the player can skip them. It only listens: nothing in your files changes.</p>
  {#if trouble}<p in:appear class="dim">{trouble}</p>{/if}

  {#if now}
    <div in:appear class="group panel">
      <div class="now">
        <span class="stext">
          <span>{status}</span>
          {#if now.ready && now.total}<span class="dim small">{`${num(now.seen)} of ${num(now.total)} episodes done`}</span>{/if}
          {#if now.now}<span class="dim small one" translate="no">{now.now.title}{#if now.now.part}{` · ${now.now.part}`}{/if}</span>{/if}
        </span>
        <button class="btn ghost small" disabled={busy || !now.ready || !now.enabled} onclick={() => run('/api/admin/intros/look', {}, 'Looking for new and changed episodes.')}><Icon name="refresh" size={16} />Look for new episodes</button>
        {#if now.ready && now.seen < now.total}
          <div transition:fold class="bar" role="progressbar" aria-label="Progress" aria-valuemin="0" aria-valuemax={now.total} aria-valuenow={now.seen}><i style="transform: scaleX({now.seen / Math.max(1, now.total)})"></i></div>
        {/if}
      </div>
      <Toggle label="Find intros and credits" hint="New and changed episodes, while nobody is watching." checked={now.enabled} onchange={(v) => run('/api/admin/intros', { enabled: v })} />
    </div>
    <p class="dim small tip">Everyone picks for themselves whether intros are skipped automatically, in Settings under Playback. Without that, a button shows up.</p>

    {#if now.rows.length}<h3>Shows</h3>{/if}
    <div class="rows" use:flow>
      {#each now.rows.slice(0, shown) as r (r.id)}
        {@const on = opened === r.id}
        <div class="item" class:on>
          <button class="row" aria-expanded={on} onclick={() => (opened = on ? '' : r.id)}>
            <span class="pic">{#if r.poster}<Cover src={r.poster} />{/if}</span>
            <span class="txt">
              <span class="t"><span translate="no">{r.title}</span>{#if r.year}<span class="dim y" translate="no">{r.year}</span>{/if}</span>
              <span class="dim small wrap">{sum(r)}</span>
              {#if r.seen && r.seen < r.files && !r.off}<span class="dim small">{`${num(r.seen)} of ${num(r.files)} done`}</span>{/if}
            </span>
            <span class="chev" class:on><Icon name="forward" size={16} /></span>
          </button>
          {#if on}
            <div transition:fold class="more">
              <Toggle label="Skipping in this show" hint="Turn it off if the button comes at the wrong time." checked={!r.off} onchange={(v) => run('/api/admin/intros/show', { show: r.id, off: !v })} />
              <div class="acts">
                {#if r.itemId}<button class="btn small" onclick={() => app.navigate(`/item/${encodeURIComponent(r.itemId!)}`)}><Icon name="film" size={16} />Open the show</button>{/if}
                <button class="btn ghost small" disabled={busy || !now.enabled} onclick={() => run('/api/admin/intros/show', { show: r.id, again: true }, 'This show goes first.')}><Icon name="refresh" size={16} />Listen again</button>
              </div>
            </div>
          {/if}
        </div>
      {/each}
    </div>
    {#if now.rows.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 40)}>Show more</button>{/if}
  {:else if !trouble}<p in:appear class="dim">Reading the library…</p>{/if}
</div>

<style>
  p { line-height: 1.45; }
  .lead { margin: 0 2px 16px; }
  .tip { margin: 10px 2px 4px; }
  .now { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; padding: 14px 16px; }
  .now .stext { flex: 1 1 220px; }
  .one { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .bar { flex: 1 1 100%; height: 6px; border-radius: 3px; overflow: hidden; background: var(--panel-hi); }
  .bar i { display: block; height: 100%; background: var(--accent); transform-origin: left; transition: transform 0.6s linear; }
  .wrap { overflow-wrap: anywhere; line-height: 1.4; }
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
  .more { padding: 2px 12px 12px 46px; }
  .acts { display: flex; flex-wrap: wrap; gap: 6px; padding-left: 16px; }
  @media (max-width: 560px) { .more { padding-left: 0; } }
</style>
