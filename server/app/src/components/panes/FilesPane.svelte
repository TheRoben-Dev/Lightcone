<script lang="ts">
  // The folders Lightcone uses, to look through by hand: what's in them, how big, how old, and whether
  // Lightcone may read and write there. Deleting asks for your password and says what goes.
  import { appear, fold } from '../../lib/motion';
  import { app } from '../../lib/store.svelte';
  import { clock, locale } from '../../lib/i18n.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import { filesAt, storage, type FileRow, type Folder, type Weight } from '../../lib/storage';
  import Icon from '../Icon.svelte';
  import MoveList from '../MoveList.svelte';
  import MoveFileSheet from '../MoveFileSheet.svelte';
  import Sheet from '../Sheet.svelte';

  const at = $derived(app.route.name === 'settings' ? (app.route.query.get('in') ?? '') : '');
  let folder = $state.raw<Folder | null>(null);
  let trouble = $state('');
  let loading = $state(false);
  let sort = $state<'name' | 'size' | 'changed'>('name');
  let shown = $state(200);
  let trying = $state(false);
  let tried = $state<{ state: string; title: string; text: string } | null>(null);

  let asked = 0;
  async function load(path: string) {
    const mine = ++asked;
    loading = true;
    try {
      const f = await storage.files(path);
      if (mine !== asked) return;
      folder = f;
      trouble = '';
    } catch (e) {
      if (mine !== asked) return;
      folder = { path, parent: path.slice(0, path.lastIndexOf('/')), more: 0, items: [] };
      trouble = (e as Error).message;
    } finally {
      if (mine === asked) loading = false;
    }
  }
  $effect(() => {
    tried = null;
    shown = 200;
    void load(at);
  });

  const rows = $derived.by(() => {
    const l = [...(folder?.items ?? [])];
    if (sort === 'size') l.sort((a, b) => (b.size ?? -1) - (a.size ?? -1));
    if (sort === 'changed') l.sort((a, b) => (b.changed ?? '').localeCompare(a.changed ?? ''));
    return l;
  });
  const when = (d?: string | null) => {
    if (!d) return '';
    const t = new Date(d);
    return `${t.toLocaleDateString(locale(), { day: 'numeric', month: 'short', year: 'numeric' })}, ${clock(t)}`;
  };
  const about = (r: FileRow) => [r.kind === 'link' ? 'Link, not followed' : r.size != null ? (r.size ? fmtBytes(r.size) : 'Empty') : '', when(r.changed)].filter(Boolean).join(' · ');
  const may = (r: { read?: boolean | null; write?: boolean | null }) => (r.read === false ? 'No access' : r.write === false ? 'Read-only' : '');

  async function tryIt() {
    trying = true;
    try {
      tried = await storage.try(at);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      trying = false;
    }
  }

  let moving = $state.raw<FileRow | null>(null);

  // ---- deleting
  let going = $state.raw<FileRow | null>(null);
  let weight = $state.raw<Weight | null>(null);
  let no = $state('');
  let pw = $state('');
  let deleting = $state(false);
  async function ask(r: FileRow) {
    going = r;
    weight = null;
    no = '';
    pw = '';
    try {
      const w = await storage.weigh(r.path);
      if (going === r) weight = w;
    } catch (e) {
      if (going === r) no = (e as Error).message;
    }
  }
  async function remove(e: Event) {
    e.preventDefault();
    if (!going || !weight) return;
    deleting = true;
    try {
      await storage.remove(going.path, pw, weight);
      app.notify(`Deleted. ${fmtBytes(weight.size)} freed.`, 'good');
      going = null;
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      pw = '';
      deleting = false;
      void load(at);
    }
  }
  const count = (w: Weight) => `${w.files.toLocaleString()} ${w.files === 1 ? 'file' : 'files'}${w.folders ? ` and ${w.folders.toLocaleString()} ${w.folders === 1 ? 'folder' : 'folders'} inside` : ''}`;
</script>

<div class="sp">
  <p class="dim lead">The folders Lightcone uses, as they are on the server and the NAS.</p>
  <MoveList ondone={() => load(at)} />

  <div class="group panel" aria-busy={loading}>
    <div class="top">
      {#if at}<button class="btn ghost small" onclick={() => app.navigate(filesAt(folder?.path === at ? (folder.parent ?? '') : ''))}><Icon name="back" size={16} />Up</button>{/if}
      <span class="path" translate="no">{at || 'All places'}</span>
      {#if at && folder && !trouble}
        {#if may(folder)}<span in:appear class="tag bad">{may(folder)}</span>{/if}
        {#if folder.free != null}<span class="dim small">{fmtBytes(folder.free)} free</span>{/if}
        <button class="btn ghost small" disabled={trying} onclick={tryIt}>{trying ? 'Trying…' : 'Test writing here'}</button>
      {/if}
    </div>
    {#if tried}
      <div transition:fold class="srow"><span class="ico" class:bad={tried.state !== 'ok'}><Icon name={tried.state === 'ok' ? 'check' : 'info'} size={18} /></span><span class="stext"><span>{tried.title}</span><span class="dim small wrap">{tried.text}</span></span>{#if tried.state !== 'ok'}<button class="btn ghost small" onclick={() => app.navigate('/settings/storage')}>How to fix it</button>{/if}</div>
    {/if}
    {#if trouble}<p in:appear class="note">{trouble}</p>
    {:else if folder && !folder.items.length}<p in:appear class="note dim">{at ? 'This folder is empty.' : 'Lightcone uses no folders yet. Add one under Libraries.'}</p>{/if}
    {#if at && rows.length > 1}
      <div class="sorts dim small"><span>Sort by</span>{#each [['name', 'Name'], ['size', 'Size'], ['changed', 'Newest']] as const as [id, label]}<button class:on={sort === id} aria-pressed={sort === id} onclick={() => (sort = id)}>{label}</button>{/each}</div>
    {/if}
    {#key folder?.path}
      <div in:appear>
        {#each rows.slice(0, shown) as r (r.path)}
          <div class="row">
            {#if r.kind === 'folder'}
              <button class="open" onclick={() => app.navigate(filesAt(r.path))}>
                <span class="ico"><Icon name="folder" size={18} /></span>
                <span class="stext"><span class="wrap" translate="no">{r.name}</span>{#if about(r)}<span class="dim small">{about(r)}</span>{/if}</span>
                {#if may(r) && may(r) !== may(folder!)}<span class="tag" class:bad={r.read === false}>{may(r)}</span>{/if}
              </button>
            {:else}
              <div class="open">
                <span class="ico dimmed"><Icon name={r.kind === 'link' ? 'link' : /\.(mkv|mp4|m4v|avi|mov|ts|webm|wmv|mpg|m2ts)$/i.test(r.name) ? 'film' : /\.(srt|ass|ssa|sub|sup|vtt|idx)$/i.test(r.name) ? 'subtitles' : /\.(jpe?g|png|webp|gif)$/i.test(r.name) ? 'image' : 'log'} size={18} /></span>
                <span class="stext"><span class="wrap" translate="no">{r.name}</span><span class="dim small">{about(r)}</span></span>
                {#if may(r)}<span class="tag bad">{may(r)}</span>{/if}
              </div>
            {/if}
            {#if at && r.kind !== 'link'}<button class="btn ghost small bin" aria-label={`Move ${r.name}`} title="Move to another folder" onclick={() => (moving = r)}><Icon name="move" size={16} /></button>{/if}
            {#if at}<button class="btn ghost small bin" aria-label={`Delete ${r.name}`} title="Delete" onclick={() => ask(r)}><Icon name="trash" size={16} /></button>{/if}
          </div>
        {/each}
      </div>
    {/key}
    {#if rows.length > shown}<button class="note" onclick={() => (shown += 400)}>Show more</button>{/if}
    {#if folder?.more}<p class="note dim">{`${folder.more.toLocaleString()} more that aren’t listed: this folder is too full to show all of it.`}</p>{/if}
  </div>
</div>

<MoveFileSheet row={moving} onclose={() => (moving = null)} />
<Sheet open={!!going} onclose={() => { if (!deleting) going = null; }} title="Delete from disk">
  {#if going}
    <form class="del" onsubmit={remove}>
      <p class="wrap"><b translate="no">{going.name}</b></p>
      {#if no}<p in:appear>{no}</p>
      {:else if !weight}<p class="dim">Looking at what’s in it…</p>
      {:else}
        <div in:appear class="what">
          <p>{#if going.kind === 'link'}Only the link goes. What it points to stays.{:else}{weight.folder ? `${count(weight)}. ` : ''}Frees <b>{fmtBytes(weight.size)}</b>. This can’t be undone.{/if}</p>
          {#if weight.warn}<p class="warn">{weight.warn}</p>{/if}
          {#if weight.folder && weight.names.length}
            <ul translate="no">{#each weight.names as n}<li>{n}</li>{/each}{#if weight.files > weight.names.length}<li class="dim">{`and ${(weight.files - weight.names.length).toLocaleString()} more`}</li>{/if}</ul>
          {/if}
          <!-- svelte-ignore a11y_autofocus -->
          <input class="input" type="password" bind:value={pw} placeholder="Your password" autocomplete="current-password" autofocus />
          <div class="btns">
            <button class="btn danger" disabled={!pw || deleting}><Icon name="trash" size={18} />{deleting ? 'Deleting…' : 'Delete'}</button>
            <button type="button" class="btn ghost" disabled={deleting} onclick={() => (going = null)}>Cancel</button>
          </div>
        </div>
      {/if}
    </form>
  {/if}
</Sheet>

<style>
  .lead { margin: 0 2px 16px; line-height: 1.45; }
  .group .stext > span.wrap, .wrap { white-space: normal; overflow-wrap: anywhere; line-height: 1.4; }
  .top { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; min-height: 56px; padding: 8px 12px 8px 16px; }
  .path { flex: 1 1 200px; font: 13px/1.5 ui-monospace, Menlo, monospace; overflow-wrap: anywhere; }
  .note { display: block; width: 100%; margin: 0; padding: 16px; line-height: 1.45; }
  .sorts { display: flex; align-items: center; gap: 4px; padding: 4px 16px; }
  .sorts button { min-height: 34px; padding: 0 10px; border-radius: var(--radius); color: var(--dim); font-size: 13px; transition: color 0.2s, background-color 0.2s; }
  .sorts button.on { color: var(--text); background: var(--panel-hi); }
  .row { display: flex; align-items: center; padding-right: 8px; }
  .row + .row { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .open { flex: 1; min-width: 0; display: flex; align-items: center; gap: 12px; min-height: 56px; padding: 7px 8px 7px 16px; text-align: left; transition: background-color 0.18s; }
  @media (hover: hover) { button.open:hover { background: rgba(var(--text-rgb), 0.05); } }
  .ico.bad { color: var(--bad); }
  .dimmed { color: var(--dim); }
  .tag { flex: none; margin: 0; }
  .bin { color: var(--dim); }
  .del, .what { display: flex; flex-direction: column; gap: 12px; padding: 0 2px 4px; }
  .del p { margin: 0; line-height: 1.45; }
  .warn { color: var(--bad); }
  ul { list-style: none; margin: 0; padding: 10px 12px; max-height: 200px; overflow: auto; border-radius: var(--radius); background: var(--bg); font-size: 13px; line-height: 1.6; overflow-wrap: anywhere; }
  .danger { background: var(--bad); color: #fff; }
  .btns { display: flex; gap: 10px; flex-wrap: wrap; }
</style>
