<script lang="ts">
  // Libraries: Movies and Shows, and the folders each one reads. Existing media folders and
  // NAS shares can be added directly; nothing is moved or renamed.
  import { appear, fold } from '../../lib/motion';
  import { get, post, del } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import { filesAt } from '../../lib/storage';
  import Icon from '../Icon.svelte';
  import FolderPicker from '../FolderPicker.svelte';

  type Lib = { name: string; type?: string | null; id?: string | null; paths: { path: string; exists: boolean; readable?: boolean; writable?: boolean; free?: number | null; network: boolean }[] };
  let libs = $state<Lib[] | null>(null);
  let error = $state('');
  let picking = $state<{ lib?: Lib; type?: string } | null>(null);
  let scanning = $state(false);

  async function load() {
    try {
      const order = ['movies', 'tvshows'];
      libs = (await get<Lib[]>('/api/admin/libraries')).sort((a, b) => (order.indexOf(a.type ?? '') + 9) % 9 - (order.indexOf(b.type ?? '') + 9) % 9 || a.name.localeCompare(b.name));
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  load();

  const typeName: Record<string, string> = { movies: 'Movies', tvshows: 'Shows' };
  const icon = (t?: string | null) => (t === 'tvshows' ? 'tv' : 'film');

  async function picked(path: string) {
    const p = picking;
    picking = null;
    if (!p) return;
    try {
      const r = p.lib
        ? await post<{ warning?: string | null }>(`/api/admin/libraries/${encodeURIComponent(p.lib.name)}/paths`, { path })
        : await post<{ warning?: string | null }>('/api/admin/libraries', { name: typeName[p.type!] ?? p.type, type: p.type, paths: [path] });
      if (r?.warning) app.notify(r.warning, 'error');
      else app.notify('Added. Jellyfin is reading the folder now; big folders take a while.', 'good');
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  let fixing = $state('');
  async function fixAccess(path: string) {
    fixing = path;
    try {
      const r = await post<{ readable: boolean }>('/api/admin/folders/access', { path });
      if (r.readable) {
        app.notify('Fixed. Lightcone Server can read it now; scanning.', 'good');
        await post('/api/admin/scan');
      } else app.notify(`Lightcone Server still can’t read ${path}.`, 'error');
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      fixing = '';
    }
  }
  async function removePath(lib: Lib, path: string) {
    if (!confirm(`Stop reading ${path} for ${lib.name}? The files stay where they are.`)) return;
    try {
      await del(`/api/admin/libraries/${encodeURIComponent(lib.name)}/paths?path=${encodeURIComponent(path)}`);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
    load();
  }
  async function removeLib(lib: Lib) {
    if (!confirm(`Remove the ${lib.name} library? Files stay on disk; everyone’s progress for it is kept by Jellyfin until it’s added again.`)) return;
    try {
      await del(`/api/admin/libraries/${encodeURIComponent(lib.name)}`);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
    load();
  }
  async function scan() {
    scanning = true;
    try {
      await post('/api/admin/scan');
      app.notify('Scanning all libraries. New titles appear in a minute or two.', 'good');
    } finally {
      setTimeout(() => (scanning = false), 4000);
    }
  }
  const missing = $derived(['movies', 'tvshows'].filter((t) => libs && !libs.some((l) => l.type === t)));
</script>

<div class="sp">
  {#if error}<p transition:fold class="err">{error}</p>{/if}
  {#each libs ?? [] as lib (lib.name)}
    <h3 transition:fold>{lib.name}</h3>
    <div transition:fold class="group panel">
      {#each lib.paths as p (p.path)}
        <div transition:fold class="srow">
          <span class="ico"><Icon name={p.network ? 'wifi' : 'folder'} size={18} /></span>
          <span class="stext">
            <span class="path" translate="no">{p.path}</span>
            <span class="dim small">{#if !p.exists}<span in:appear class="tag bad">Missing</span> Not reachable right now{:else if p.readable === false}<span in:appear class="tag bad">No access</span> Lightcone Server isn’t allowed to read it{:else}{#if p.writable === false}Read only, <a href="/settings/storage" onclick={(e) => (e.preventDefault(), app.navigate('/settings/storage'))}>see why</a>{:else}Read and write{/if}{' · '}{p.network ? 'Network share' : 'On this server'}{p.free ? ` · ${fmtBytes(p.free)} free` : ''}{/if}</span>
          </span>
          {#if p.exists && p.readable === false && !p.network}
            <button transition:fold class="btn small" disabled={fixing === p.path} onclick={() => fixAccess(p.path)}>{fixing === p.path ? 'Fixing…' : 'Fix access'}</button>
          {/if}
          {#if p.exists && p.readable !== false}<button class="btn ghost small" onclick={() => app.navigate(filesAt(p.path))} aria-label="Look inside" title="Look inside"><Icon name="folder" size={16} /></button>{/if}
          <button class="btn ghost small" onclick={() => removePath(lib, p.path)} aria-label="Remove folder"><Icon name="x" size={16} /></button>
        </div>
      {/each}
      <button class="srow" onclick={() => (picking = { lib })}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>Add a folder</span></span></button>
      <button class="srow" onclick={() => removeLib(lib)}><span class="ico"><Icon name="trash" size={18} /></span><span class="stext"><span class="dim">Remove this library</span></span></button>
    </div>
  {/each}

  {#if missing.length}
    <h3 transition:fold>Add a library</h3>
    <div transition:fold class="group panel">
      {#each missing as t}
        <button transition:fold class="srow" onclick={() => (picking = { type: t })}><span class="ico"><Icon name={icon(t)} size={18} /></span><span class="stext"><span>{typeName[t]}</span><span class="dim small">Pick the folder it reads</span></span><Icon name="plus" size={16} /></button>
      {/each}
    </div>
  {/if}

  <div class="group panel padded">
    <p class="dim">Libraries notice new files by themselves. If something doesn’t show up, scan everything.</p>
    <button class="btn" disabled={scanning} onclick={scan}><Icon name="refresh" size={18} />{scanning ? 'Scanning…' : 'Scan all libraries'}</button>
  </div>
</div>

<FolderPicker open={!!picking} title={picking?.lib ? `Add a folder to ${picking.lib.name}` : 'Pick the folder'} onpick={picked} onclose={() => (picking = null)} />

<style>
  /* a folder's whole path, also on a phone */
  .srow .stext .path {
    white-space: normal;
    overflow-wrap: anywhere;
  }
  a {
    color: inherit;
    text-decoration: underline;
  }
</style>
