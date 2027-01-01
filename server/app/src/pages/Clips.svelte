<script lang="ts">
  // Everyone's clips as a grid, newest first; the feed to read through is Social. Nothing here touches the movie and show library.
  import { appear, fadeOut, flow, fold, sheetIn, still } from '../lib/motion';
  import { tv } from '../lib/tv';
  import { onDestroy } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { clipView as v, clipsApi, ago, lineOf, type Clip } from '../lib/clips.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import { social } from '../lib/social.svelte';
  import AddClips from '../components/AddClips.svelte';
  import SavefileCard from '../components/SavefileCard.svelte';
  import { whenNear } from '../lib/more';
  import GameFilter from '../components/GameFilter.svelte';
  import ClipTile from '../components/ClipTile.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';

  const sorts = { added: 'Newest shared', captured: 'Newest recorded', longest: 'Longest' } as const;
  let sheet = $state(false);
  let picking = $state(false);
  let error = $state('');

  async function load(hold = false) {
    try {
      await v.load(hold);
      app.clips = !!v.info?.enabled;
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  load();
  if (!social.info) void social.refresh();
  // While clips are being prepared, keep the list moving.
  // Otherwise look now and then, for new clips, likes and comments.
  let ticks = 0;
  const timer = setInterval(() => {
    if (!document.hidden && (v.all?.some((c) => c.state === 'processing') || ++ticks % 8 === 0)) load(window.scrollY > 200);
  }, 4000);
  onDestroy(() => clearInterval(timer));

  const shown = $derived(v.shown);
  const filtered = $derived(!!(v.game || v.by || v.seen || v.q.trim()));
  const part = 60;
  let limit = $state(app.returning > 0 ? Math.max(part, v.drawn) : part);
  $effect(() => { v.drawn = limit; });
  let view = '';
  $effect(() => {
    const now = [v.game, v.by, v.seen, v.q, v.sort].join('|');
    if (view && now !== view) limit = part;
    view = now;
  });
  function latest() {
    load();
    window.scrollTo({ top: 0, behavior: still() ? 'auto' : 'smooth' });
  }
  const who = $derived(v.people.find((p) => p.id === v.by)?.name);

  // ---- picking several: always your own clips, and only the ones the list is showing
  let picks = $state<Set<string>>(new Set());
  let last = '';
  let busy = $state(false);
  let naming = $state<string | null>(null);
  const own = $derived(shown.filter((c) => c.mine));
  const chosen = $derived(own.filter((c) => picks.has(c.id)));
  const every = $derived(own.length > 0 && chosen.length === own.length);
  function stopPicking() {
    picking = false;
    picks = new Set();
    last = '';
  }
  function pickClip(c: Clip, e: MouseEvent) {
    if (!c.mine) return;
    const next = new Set(picks);
    const a = own.findIndex((x) => x.id === last), b = own.findIndex((x) => x.id === c.id);
    if (e.shiftKey && a >= 0) for (const x of own.slice(Math.min(a, b), Math.max(a, b) + 1)) next.add(x.id);
    else if (!next.delete(c.id)) next.add(c.id);
    last = c.id;
    picks = next;
    picking = true;
  }
  const many = (n: number) => (n === 1 ? '1 clip' : `${n} clips`);
  async function doAll(action: 'delete' | 'private' | 'public' | 'game', name?: string) {
    const ids = chosen.map((c) => c.id);
    if (!ids.length || busy) return;
    if (action === 'delete' && !confirm(`Delete ${many(ids.length)}? You can restore them for 7 days.`)) return;
    if (action === 'public' && !confirm(`Make ${many(ids.length)} public? Everyone who can see your page will see them.`)) return;
    busy = true;
    try {
      const r = await clipsApi.batch(ids, action, name);
      const n = many(r.done.length);
      await v.load().catch(() => {});
      if (r.problem) app.notify(r.problem, 'error');
      else app.notify(action === 'delete' ? `${n} deleted. Find them under Recently deleted for 7 days.` : action === 'private' ? `${n} private now. Only you see them.` : action === 'public' ? `${n} public now.` : name?.trim() ? `Game set for ${n}.` : `Game removed from ${n}.`, 'good');
      naming = null;
      stopPicking();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function restoreAll() {
    if (!bin?.length || busy) return;
    busy = true;
    try {
      const r = await clipsApi.batch(bin.map((c) => c.id), 'restore');
      bin = bin.filter((c) => !r.done.includes(c.id));
      if (r.problem) app.notify(r.problem, 'error');
      else { bin = null; app.notify(`${many(r.done.length)} restored.`, 'good'); }
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  let adder = $state<ReturnType<typeof AddClips> | null>(null);
  const toolsIn = (n: HTMLElement) => sheetIn(n, { duration: 320 });


  // ---- deleted clips
  let bin = $state<Clip[] | null>(null);
  async function openBin() {
    sheet = false;
    try {
      bin = await clipsApi.deleted();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function act(c: Clip, forever: boolean) {
    if (forever && !confirm(`Delete “${c.title}” for good? This can’t be undone.`)) return;
    try {
      if (forever) await clipsApi.remove(c.id, true);
      else await clipsApi.restore(c.id);
      bin = (bin ?? []).filter((x) => x.id !== c.id);
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<svelte:window
  onkeydown={(e) => { if (picking && e.key === 'Escape' && naming === null && !sheet) stopPicking(); }}
/>

<!-- Next to the game on phones, where the header has no room for it. -->
{#snippet selector()}
  {#if v.all?.some((c) => c.mine) && !tv.on}
    <button transition:fold class="btn" class:ghost={app.size !== 'compact'} class:square={app.size === 'compact'} class:lit={picking} aria-pressed={picking} onclick={() => (picking ? stopPicking() : (picking = true))} aria-label={picking ? 'Stop selecting' : 'Select clips'}><Icon name="select" size={20} />{#if app.size !== 'compact'}Select{/if}</button>
  {/if}
{/snippet}

<PageHeader title="Clips">
  {#snippet actions()}
    {#if v.all}
      <button transition:fold class="btn ghost" onclick={() => { sheet = true; }} aria-label="Sort and filter">
        <Icon name="sort" size={20} />{#if app.size !== 'compact'}<span transition:fold>{sorts[v.sort]}</span>{/if}
      </button>
    {/if}
    {#if app.size !== 'compact'}{@render selector()}{/if}
    {#if v.info?.mayShare}
      <button transition:fold class="btn" class:round={app.size === 'compact'} onclick={() => adder?.choose()} aria-label="Add clip"><Icon name="plus" size={18} />{#if app.size !== 'compact'}Add clip{/if}</button>

    {/if}
  {/snippet}
</PageHeader>

<AddClips bind:this={adder} />
{#if social.info?.savefile && v.info?.enabled && !picking && !tv.on}<SavefileCard strip />{/if}

{#if v.all && v.all.length > 0}
  <div transition:fold class="bar">
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search clips" aria-label="Search clips" bind:value={v.q} /></label>
    {#if v.games.length > 1 || v.game || (v.games.length && v.all.some((c) => !c.game))}<GameFilter />{/if}
    {#if app.size === 'compact'}{@render selector()}{/if}
    {#if v.by}
      <button transition:fold class="chip on person" onclick={() => (v.by = '')} aria-label="Stop filtering by {who}">Shared by {who}<Icon name="x" size={14} /></button>
    {/if}
    {#if v.seen}
      <button transition:fold class="chip on person" onclick={() => (v.seen = '')} aria-label="Show public and private clips"><Icon name={v.seen === 'private' ? 'lock' : 'people'} size={15} />{v.seen === 'private' ? 'Private' : 'Public'}<Icon name="x" size={14} /></button>
    {/if}
  </div>
{/if}

{#if error && !v.all}
  <div in:appear class="empty"><p>{error}</p><button class="btn" onclick={() => load()}>Try again</button></div>
{:else if v.all === null}
  <div in:appear class="grid">{#each Array(8) as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{:else if v.info && !v.info.enabled}
  <div in:appear class="empty">
    <Icon name="gamepad" size={44} stroke={1.4} />
    <p>Game clips are off on this server.</p>
    {#if app.isAdmin}<button transition:fold class="btn primary" onclick={() => app.navigate('/settings/clips')}>Set up game clips</button>{/if}
  </div>
{:else if v.all.length === 0}
  <div in:appear class="empty">
    <Icon name="gamepad" size={44} stroke={1.4} />
    <p>No clips yet.</p>
    {#if v.info?.mayShare}
      <p transition:fold class="dim">Send them from Savefile, or add a video here.</p>
      <div transition:fold class="btns">
        <button class="btn primary" onclick={() => app.navigate('/settings/clips')}>Connect Savefile</button>
        <button class="btn" onclick={() => adder?.choose()}>Add clip</button>
      </div>
    {/if}
  </div>
{:else if shown.length === 0}
  <div in:appear class="empty">
    <p>No clips match.</p>
    {#if filtered}<button transition:fold class="btn" onclick={() => { v.game = ''; v.by = ''; v.seen = ''; v.q = ''; }}>Show all clips</button>{/if}
  </div>
{:else}
  <div in:appear class="grid" class:under={picking} use:flow>
    {#each shown.slice(0, limit) as c, i (c.id)}<ClipTile clip={c} {picking} picked={picks.has(c.id)} onpick={tv.on ? undefined : (e) => pickClip(c, e)} />{/each}
  </div>
  {#if shown.length > limit}<div use:whenNear={() => (limit += part)} class="more"></div>{/if}
{/if}

{#if v.waiting}
  <button transition:fold class="btn primary fresh" onclick={latest}><Icon name="upload" size={17} />{v.waiting === 1 ? '1 new clip' : `${v.waiting} new clips`}</button>
{/if}

{#if picking}
  <div class="tools panel" role="toolbar" aria-label="Selected clips" in:toolsIn out:fadeOut={{ duration: 180 }}>
    <div class="count">
      <button class="btn round ghost" onclick={stopPicking} aria-label="Stop selecting"><Icon name="x" size={20} /></button>
      <span class="num" aria-live="polite">{chosen.length ? `${chosen.length} selected` : 'Select clips'}</span>
      <button class="btn ghost all" disabled={!own.length} onclick={() => (picks = every ? new Set() : new Set(own.map((c) => c.id)))}>{every ? 'Select none' : `Select all ${own.length}`}</button>
    </div>
    <div class="do">
      <button class="act" disabled={!chosen.length || busy} onclick={() => doAll('public')}><Icon name="people" size={20} /><span>Public</span></button>
      <button class="act" disabled={!chosen.length || busy} onclick={() => doAll('private')}><Icon name="lock" size={20} /><span>Private</span></button>
      <button class="act" disabled={!chosen.length || busy} onclick={() => (naming = new Set(chosen.map((c) => c.game ?? '')).size === 1 ? chosen[0].game ?? '' : '')}><Icon name="gamepad" size={20} /><span>Game</span></button>
      <button class="act bad" disabled={!chosen.length || busy} onclick={() => doAll('delete')}><Icon name="trash" size={20} /><span>Delete</span></button>
    </div>
  </div>
{/if}

<Sheet open={naming !== null} onclose={() => (naming = null)} title="Game for {many(chosen.length)}">
  <form class="form" onsubmit={(e) => { e.preventDefault(); doAll('game', naming ?? ''); }}>
    <label><span class="dim">Game</span><input class="input" maxlength="80" list="clip-games" bind:value={naming} placeholder="Leave empty for no game" /></label>
    <datalist id="clip-games">{#each v.games as g}<option value={g.name}></option>{/each}</datalist>
    <button class="btn primary" disabled={busy}>Save</button>
  </form>
</Sheet>

<Sheet open={sheet} onclose={() => (sheet = false)} title="Sort and filter">
  <h4 class="label dim">Sort by</h4>
  <div class="wrap">
    {#each Object.entries(sorts) as [id, label]}
      <button class="chip" class:on={v.sort === id} onclick={() => { v.sort = id as keyof typeof sorts; }}>{label}</button>
    {/each}
  </div>
  <h4 class="label dim">Shared by</h4>
  <div class="wrap">
    <button class="chip" class:on={!v.by} onclick={() => { v.by = ''; }}>Everyone</button>
    {#each v.people as p (p.id)}
      <button class="chip" class:on={v.by === p.id} onclick={() => { v.by = p.id; }}>{p.name}<span class="n">{p.n}</span></button>
    {/each}
  </div>
  {#if v.seen || v.all?.some((c) => c.private)}
    <h4 class="label dim">Who can see them</h4>
    <div class="wrap">
      <button class="chip" class:on={!v.seen} onclick={() => { v.seen = ''; }}>All clips</button>
      <button class="chip" class:on={v.seen === 'public'} onclick={() => { v.seen = 'public'; }}>Public</button>
      <button class="chip" class:on={v.seen === 'private'} onclick={() => { v.seen = 'private'; }}><Icon name="lock" size={14} />Private</button>
    </div>
  {/if}
  {#if v.info?.mayShare}
    <button transition:fold class="btn ghost binbtn" onclick={openBin}><Icon name="trash" size={18} />Recently deleted</button>
  {/if}
</Sheet>

<Sheet open={bin !== null} onclose={() => (bin = null)} title="Recently deleted">
  {#if bin?.length === 0}
    <p in:appear class="dim none">Nothing here. Deleted clips and screenshots stay for 7 days.</p>
  {:else}
    {#if (bin?.length ?? 0) > 1}<button transition:fold class="btn restore" disabled={busy} onclick={restoreAll}><Icon name="refresh" size={18} />Restore all</button>{/if}
    {#each bin ?? [] as c (c.id)}
      <div transition:fold class="q">
        <span class="qt"><span class="name" translate="no">{lineOf(c)}</span><span class="dim small" translate="no">{c.by.name} · deleted {ago(c.deleted!)} · {fmtBytes(c.size)}</span></span>
        <button class="btn small" onclick={() => act(c, false)}>Restore</button>
        <button class="btn round ghost" onclick={() => act(c, true)} aria-label="Delete {c.title} for good"><Icon name="trash" size={18} /></button>
      </div>
    {/each}
  {/if}
</Sheet>

<style>
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(100%, 260px), 1fr));
    gap: 24px 16px;
    padding: 6px var(--gutter) 30px;
  }
  .ph { aspect-ratio: 16/9; border-radius: var(--radius); }
  .more { height: 1px; }
  .fresh { position: fixed; z-index: 44; top: calc(var(--safe-top) + 14px); left: calc(50% + var(--rail, 0px) / 2); translate: -50% 0; border-radius: 999px; box-shadow: 0 10px 30px rgba(0, 0, 0, 0.45); }
  .square { flex: none; width: 46px; padding: 0; margin-left: auto; }
  .lit { color: var(--accent-text); }
  .restore { margin-bottom: 8px; }
  .tools {
    position: fixed;
    z-index: 46;
    left: calc(var(--rail, 0px) + 10px);
    right: 10px;
    bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 10px);
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 2px 14px;
    padding: 6px 8px;
    border-radius: 18px;
    background: var(--panel);
    box-shadow: 0 12px 40px rgba(0, 0, 0, 0.45);
  }
  :global(:is(.size-regular, .size-medium)) .tools { left: calc(var(--rail, 0px) + var(--gutter, 20px)); right: var(--gutter, 20px); max-width: 760px; margin: 0 auto; }
  .count { display: flex; align-items: center; gap: 4px; flex: 1 1 260px; }
  .count .num { flex: 1; font-weight: 600; font-size: 15px; white-space: nowrap; }
  .all { padding: 0 12px; font-size: 14.5px; color: var(--accent-text); }
  .do { display: flex; flex: 1 1 290px; }
  .act { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 3px; min-height: 50px; border-radius: 12px; font-size: 12px; font-weight: 600; transition: opacity 0.2s, background-color 0.2s, transform 0.15s; }
  .act:active { transform: scale(0.95); }
  .act:disabled, .all:disabled { opacity: 0.35; }
  .act.bad { color: var(--bad); }
  @media (hover: hover) { .act:not(:disabled):hover { background: rgba(var(--text-rgb), 0.08); } }
  .grid.under { padding-bottom: 150px; }
  .bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 10px 12px;
    padding: 0 var(--gutter) 16px;
  }
  .find {
    position: relative;
    flex: 1 1 220px;
    max-width: 340px;
    color: var(--dim);
  }
  .find :global(svg) { position: absolute; left: 13px; top: 13px; pointer-events: none; }
  .find .input { min-height: 44px; padding-left: 40px; color: var(--text); font-size: 16px; }
  @media (max-width: 599px) { .find { max-width: none; flex-basis: 100%; } }
  .wrap { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 8px; }
  .chip {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    flex: none;
    min-height: 40px;
    padding: 0 15px;
    border-radius: 999px;
    background: var(--panel-hi);
    border: 1px solid var(--line);
    font-size: 14.5px;
    font-weight: 600;
    white-space: nowrap;
    transition: background-color 0.2s, color 0.2s, transform 0.15s;
  }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .n { opacity: 0.6; font-size: 12.5px; font-variant-numeric: tabular-nums; }
  h4 { margin: 10px 4px 8px; font-size: 13px; font-weight: 600; }
  .binbtn { margin-top: 10px; padding-left: 4px; }
  .empty {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 12px;
    padding: 12vh var(--gutter);
    text-align: center;
  }
  .empty p { margin: 0; }
  .empty > :global(svg) { color: var(--dim); }
  .btns { display: flex; flex-wrap: wrap; justify-content: center; gap: 10px; margin-top: 6px; }
  .q { display: flex; align-items: center; gap: 10px; min-height: 58px; }
  .qt { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; font-size: 15px; }
  .small { font-size: 13px; }
  .btn.small { min-height: 38px; padding: 0 12px; font-size: 14px; }
  .bad { color: var(--bad); }
  .form { display: grid; gap: 14px; }
  .form label { display: grid; gap: 6px; font-size: 13px; min-width: 0; }
  .form label span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .none { margin: 4px 4px 12px; }
</style>
