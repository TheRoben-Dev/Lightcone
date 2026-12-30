<script lang="ts">
  // Picks a folder on the server (inside the shared folders: /srv, /mnt, /media and NAS shares).
  import { appear, fold } from '../lib/motion';
  import { get, post } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  let { open, title = 'Choose a folder', onpick, onclose }: { open: boolean; title?: string; onpick: (path: string) => void; onclose: () => void } = $props();

  type Listing = { path: string; parent: string | null; dirs: { name: string; path: string; free?: number | null }[] };
  let at = $state<Listing | null>(null);
  let newName = $state('');
  let making = $state(false);

  async function go(path: string) {
    try {
      at = await get<Listing>(`/api/admin/fs?path=${encodeURIComponent(path)}`);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  $effect(() => {
    if (open && !at) go('');
  });
  // A folder outside the shared ones: the host helper mounts it into the stack (a short restart).
  let other = $state(false);
  let otherPath = $state('');
  let adding = $state('');
  async function addOther() {
    const path = otherPath.trim();
    if (!path) return;
    adding = 'Sharing the folder…';
    try {
      const r = await post<{ path: string; restarting: boolean; readable: boolean }>('/api/admin/folders', { path });
      if (r.restarting) {
        // The old server keeps answering until Jellyfin has stopped; wait for one that can open the folder.
        adding = 'Restarting Lightcone Server so it can see the folder (up to a minute)…';
        for (let i = 0; i < 90; i++) {
          await new Promise((ok) => setTimeout(ok, 2000));
          try {
            await get(`/api/admin/fs?path=${encodeURIComponent(r.path)}`);
            break;
          } catch {
            // still restarting
          }
        }
      }
      if (!r.readable) app.notify(`Shared, but Lightcone Server still can’t read ${r.path}. Check its permissions.`, 'error');
      other = false;
      otherPath = '';
      await go(r.path);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      adding = '';
    }
  }
  async function mkdir() {
    if (!at?.path || !newName.trim()) return;
    try {
      const r = await post<{ path: string }>('/api/admin/fs/mkdir', { path: `${at.path}/${newName.trim()}` });
      newName = '';
      making = false;
      go(r.path);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<Sheet {open} onclose={() => { at = null; onclose(); }} {title}>
  {#if at}
    <div transition:fold class="fp">
      <div class="crumb">
        {#if at.parent !== null}
          <button transition:fold class="btn ghost small" onclick={() => go(at!.parent ?? '')}><Icon name="back" size={16} />Up</button>
        {/if}
        <span class="path">{at.path || 'Shared folders'}</span>
      </div>
      <div class="list">
        {#each at.dirs as d (d.path)}
          <button transition:fold class="dir" onclick={() => go(d.path)}>
            <Icon name="folder" size={18} />
            <span translate="no">{d.name}</span>
            {#if d.free}<span transition:fold class="dim small">{fmtBytes(d.free)} free</span>{/if}
          </button>
        {:else}
          <p in:appear class="dim empty">No folders in here.</p>
        {/each}
      </div>
      {#if at.path}
        {#if making}
          <form transition:fold class="mk" onsubmit={(e) => { e.preventDefault(); mkdir(); }}>
            <input class="input" bind:value={newName} placeholder="New folder name" />
            <button class="btn">Make</button>
          </form>
        {/if}
        <div in:appear class="btns">
          <button class="btn primary" onclick={() => { const p = at!.path; at = null; onpick(p); }}>Use this folder</button>
          {#if !making}<button transition:fold class="btn ghost" onclick={() => (making = true)}><Icon name="plus" size={16} />New folder</button>{/if}
        </div>
      {:else}
        <p in:appear class="dim small hint">These are the folders Lightcone Server can see. A NAS you add under Storage shows up in /mnt/lightcone.</p>
        {#if adding}
          <p in:appear class="small">{adding}</p>
        {:else if other}
          <form in:appear class="mk" onsubmit={(e) => { e.preventDefault(); addOther(); }}>
            <input class="input" bind:value={otherPath} placeholder="/data/movies" autocapitalize="off" spellcheck="false" />
            <button class="btn primary" disabled={!otherPath.trim().startsWith('/')}>Share</button>
          </form>
          <p in:appear class="dim small hint">Any folder on this machine. It’s shared with Jellyfin and Lightcone Server (read access for the lightcone-media group); nothing is moved.</p>
        {:else}
          <button in:appear class="btn ghost" onclick={() => (other = true)}><Icon name="plus" size={16} />Another folder on this server…</button>
        {/if}
      {/if}
    </div>
  {/if}
</Sheet>

<style>
  .fp {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 0 2px 4px;
  }
  .crumb {
    display: flex;
    align-items: center;
    gap: 8px;
    min-height: 36px;
  }
  .path {
    font-family: ui-monospace, Menlo, monospace;
    font-size: 13px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .list {
    display: flex;
    flex-direction: column;
    max-height: 46vh;
    overflow: auto;
    border-radius: var(--radius);
    background: var(--bg);
  }
  .dir {
    display: flex;
    align-items: center;
    gap: 10px;
    min-height: 46px;
    padding: 0 12px;
    text-align: left;
    color: var(--text);
  }
  .dir span:first-of-type {
    flex: 1;
  }
  .dir:active {
    background: var(--panel-hi);
  }
  .dir :global(svg) {
    color: var(--accent-text);
  }
  .empty {
    padding: 14px;
    margin: 0;
  }
  .mk {
    display: flex;
    gap: 8px;
  }
  .btns {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
  }
  .small {
    font-size: 13px;
  }
  .btn.small {
    min-height: 34px;
    padding: 0 10px;
    font-size: 14px;
  }
  .hint {
    margin: 0;
    line-height: 1.45;
  }
</style>
