<script lang="ts">
  // Picks the folder a file or folder from Settings › Files goes into.
  import { app } from '../lib/store.svelte';
  import { appear, fold } from '../lib/motion';
  import { moves } from '../lib/moves.svelte';
  import { storage, type FileRow, type Folder } from '../lib/storage';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { row, onclose }: { /** Null closes it. */ row: FileRow | null; onclose: () => void } = $props();
  let at = $state('');
  let folder = $state.raw<Folder | null>(null);
  let verdict = $state.raw<{ no?: string | null; warn?: string | null } | null>(null);
  let trouble = $state('');
  let busy = $state(false);
  let asked = 0;

  async function go(path: string) {
    const mine = ++asked;
    at = path;
    verdict = null;
    trouble = '';
    try {
      const [f, v] = await Promise.all([storage.files(path), path && row ? moves.planFile(row.path, path) : null]);
      if (mine === asked) [folder, verdict] = [f, v];
    } catch (e) {
      if (mine === asked) [folder, trouble] = [{ path, parent: path.slice(0, path.lastIndexOf('/')), more: 0, items: [] }, (e as Error).message];
    }
  }
  $effect(() => {
    if (row) void go('');
  });
  const folders = $derived((folder?.items ?? []).filter((r) => r.kind === 'folder' && r.path !== row?.path));

  async function start() {
    if (!row) return;
    busy = true;
    try {
      await moves.startFile(row.path, at);
      app.notify('Moving. The original goes once the copy has been checked.', 'good');
      onclose();
    } catch (e) {
      trouble = (e as Error).message;
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={!!row} {onclose} title="Move to another folder" wide>
  {#if row}
    <div class="box">
      <p class="wrap"><b translate="no">{row.name}</b></p>
      <div class="list">
        <div class="top">
          {#if at}<button class="btn ghost small" onclick={() => go(folder?.path === at ? (folder.parent ?? '') : '')}><Icon name="back" size={16} />Up</button>{/if}
          <span class="path" translate="no">{at || 'Where to?'}</span>
          {#if at && folder?.free != null}<span class="dim small">{fmtBytes(folder.free)} free</span>{/if}
        </div>
        {#key folder?.path}
          <div in:appear class="rows">
            {#each folders as r (r.path)}<button class="row" onclick={() => go(r.path)}><Icon name="folder" size={18} /><span class="wrap" translate="no">{r.name}</span></button>
            {:else}{#if folder && !trouble}<p class="dim small none">No folders in here.</p>{/if}{/each}
          </div>
        {/key}
      </div>
      {#if trouble || verdict?.no}<p transition:fold class="dim">{trouble || verdict?.no}</p>{/if}
      {#if verdict?.warn}<p transition:fold class="warn">{verdict.warn}</p>{/if}
      <button class="btn primary" disabled={!at || !verdict || !!verdict.no || !!trouble || busy} onclick={start}><Icon name="move" size={18} />{busy ? 'Starting…' : 'Move here'}</button>
    </div>
  {/if}
</Sheet>

<style>
  .box { display: flex; flex-direction: column; gap: 14px; padding: 0 2px 4px; }
  p { margin: 0; line-height: 1.45; }
  .wrap { overflow-wrap: anywhere; }
  .list { border-radius: var(--radius); background: var(--panel-hi); overflow: hidden; }
  .top { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 12px; min-height: 52px; padding: 8px 14px; border-bottom: 1px solid var(--line); }
  .path { flex: 1 1 160px; font: 13px/1.5 ui-monospace, Menlo, monospace; overflow-wrap: anywhere; }
  .rows { height: min(42vh, 320px); overflow: auto; }
  .row { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 48px; padding: 6px 16px; text-align: left; transition: background-color 0.18s; }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.05); } }
  .none { padding: 16px; }
  .warn { color: var(--bad); }
  .btn.primary { align-self: flex-start; }
</style>
