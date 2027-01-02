<script lang="ts">
  // Libraries: Movies and Shows, and the folders each one reads. Existing media folders and
  // NAS shares can be added directly; nothing is moved or renamed.
  import { onMount } from 'svelte';
  import { appear, fold } from '../../lib/motion';
  import { get, post, del } from '../../lib/api';
  import { clock } from '../../lib/i18n.svelte';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import { filesAt } from '../../lib/storage';
  import Icon from '../Icon.svelte';
  import FolderPicker from '../FolderPicker.svelte';
  import LibraryOptions from '../LibraryOptions.svelte';

  type Lib = { name: string; type?: string | null; id?: string | null; paths: { path: string; exists: boolean; readable?: boolean; writable?: boolean; free?: number | null; network: boolean }[] };
  let libs = $state<Lib[] | null>(null);
  let error = $state('');
  let options = $state<Lib | null>(null);
  let picking = $state<{ lib?: Lib; type?: string } | null>(null);
  type Scan = { running: boolean; percent: number; stopping: boolean; ended?: string | null; result?: string | null; moving: boolean };
  let scan = $state<Scan | null>(null);
  let asking = $state(false);
  const took = (s: Scan) => {
    if (scan?.running && !s.running) app.dirty++;   // the rest of the site has new titles to show
    scan = s;
  };
  onMount(() => {
    let timer: ReturnType<typeof setTimeout>, gone = false;
    const look = async () => {
      try {
        if (!document.hidden) took(await get<Scan>('/api/admin/scan'));
      } catch {
        /* the next one */
      }
      if (!gone) timer = setTimeout(look, scan?.running ? 2000 : 8000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); };
  });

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
      else app.notify('Added. The folder is being read now; big folders take a while.', 'good');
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
    if (!confirm(`Remove the ${lib.name} library? Files stay on disk; everyone’s progress for it is kept until it’s added again.`)) return;
    try {
      await del(`/api/admin/libraries/${encodeURIComponent(lib.name)}`);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
    load();
  }
  async function startScan() {
    asking = true;
    try {
      await post('/api/admin/scan');
      scan = { ...(scan ?? { stopping: false, moving: false }), running: true, percent: 0, stopping: false };
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      asking = false;
    }
  }
  async function stopScan() {
    if (!confirm(scan?.moving ? 'Stop the scan? A title that is being moved waits for it, so another scan starts right after.' : 'Stop the scan? What it found so far stays.')) return;
    asking = true;
    try {
      took(await del<Scan>('/api/admin/scan'));
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      asking = false;
    }
  }
  const when = (iso: string) => {
    const d = new Date(iso);
    return d.toDateString() === new Date().toDateString() ? `today at ${clock(d)}` : `${d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })} at ${clock(d)}`;
  };
  const last = $derived(!scan?.ended ? 'No scan has finished yet' : scan.result === 'completed' ? `Last finished ${when(scan.ended)}`
    : scan.result === 'cancelled' || scan.result === 'aborted' ? `The last one was stopped ${when(scan.ended)}` : `The last one failed ${when(scan.ended)}`);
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
      <button class="srow" onclick={() => (options = lib)}><span class="ico"><Icon name="settings" size={18} /></span><span class="stext"><span>Options</span><span class="dim small">Seek bar previews, new files, where film details come from</span></span><Icon name="forward" size={16} /></button>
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

  <h3>Library scan</h3>
  <div class="group panel">
    <div class="srow">
      <span class="ico"><Icon name="refresh" size={18} /></span>
      <span class="stext" role="status">
        <span>{!scan ? 'Checking…' : scan.stopping ? 'Stopping…' : scan.running ? `Scanning all libraries: ${scan.percent}%` : 'Not scanning'}</span>
        {#if scan?.running}<span transition:fold class="meter"><i style="width: {scan.percent}%"></i></span>{/if}
        {#if scan}<span class="dim small wrap">{last}{scan.moving && scan.running ? ' · A move is waiting for this scan' : ''}</span>{/if}
      </span>
      {#if scan?.running}<button class="btn ghost small" disabled={asking || scan.stopping} onclick={stopScan}><Icon name="x" size={16} />Stop</button>
      {:else}<button class="btn small" disabled={asking || !scan} onclick={startScan}>Scan now</button>{/if}
    </div>
    <div class="srow"><span class="dim small wrap">Libraries notice new files by themselves. If something doesn’t show up, scan everything.</span></div>
  </div>
</div>

<LibraryOptions library={options && { name: options.name, type: options.type, network: options.paths.some((p) => p.network) }} onclose={() => (options = null)} />
<FolderPicker open={!!picking} title={picking?.lib ? `Add a folder to ${picking.lib.name}` : 'Pick the folder'} onpick={picked} onclose={() => (picking = null)} />

<style>
  /* a folder's whole path, also on a phone */
  .srow .stext .path {
    white-space: normal;
    overflow-wrap: anywhere;
  }
  .wrap { white-space: normal; }
  a {
    color: inherit;
    text-decoration: underline;
  }
</style>
