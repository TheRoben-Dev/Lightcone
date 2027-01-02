<script lang="ts">
  // Storage: NAS shares (mounted on the server by its host helper, then usable as library folders),
  // the Inbox network share for copying files in, and folders the sorter watches.
  import { appear, fold } from '../../lib/motion';
  import { get, post, put, del } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Icon from '../Icon.svelte';
  import Sheet from '../Sheet.svelte';
  import Toggle from '../Toggle.svelte';
  import { filesAt } from '../../lib/storage';
  import StorageAccess from '../StorageAccess.svelte';
  import UploadPlace from '../UploadPlace.svelte';
  import FolderPicker from '../FolderPicker.svelte';

  type Mount = { name: string; kind: 'smb' | 'nfs'; server: string; share: string; path: string; readOnly: boolean; state: string; free?: number | null };
  type Samba = { installed: boolean; enabled: boolean; active: boolean; share: string; user: string };

  let mounts = $state<Mount[] | null>(null);
  let own = $state<{ path: string; source: string; kind: string; readOnly: boolean }[]>([]);
  let samba = $state<Samba | null>(null);
  let folders = $state<{ path: string; exists: boolean; readable: boolean }[]>([]);
  let helperError = $state('');
  let watched = $state<string[]>([]);
  let autoFile = $state(true);
  let picking = $state(false);

  async function load() {
    get<typeof own>('/api/admin/storage/shares').then((r) => (own = r), () => {});
    try {
      mounts = (await get<{ mounts: Mount[] }>('/api/admin/mounts')).mounts;
      samba = await get<Samba>('/api/admin/samba');
      // An older host helper (before test.2) doesn't know folders yet.
      folders = await get<{ folders: { path: string; exists: boolean; readable: boolean }[] }>('/api/admin/folders').then((r) => r.folders, () => []);
      helperError = '';
    } catch (e) {
      helperError = (e as Error).message;
    }
    const inbox = await get<{ watched?: string[] | null; autoFile: boolean }>('/api/media/inbox');
    watched = inbox.watched ?? [];
    autoFile = inbox.autoFile;
  }
  load();

  // ---- add a NAS share
  let form = $state<{ kind: 'smb' | 'nfs'; server: string; share: string; name: string; username: string; password: string; readOnly: boolean } | null>(null);
  let adding = $state(false);
  function suggestName() {
    if (form && !form.name) form.name = (form.share.split(/[/\\]/).filter(Boolean).pop() ?? form.server).toLowerCase().replace(/[^a-z0-9-]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 32);
  }
  async function addMount(e: Event) {
    e.preventDefault();
    if (!form) return;
    adding = true;
    try {
      const r = await post<{ path: string }>('/api/admin/mounts', form);
      app.notify(`Connected. It’s at ${r.path}; add it to a library under Libraries.`, 'good');
      form = null;
      load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      adding = false;
    }
  }
  async function removeMount(m: Mount) {
    if (!confirm(`Disconnect ${m.name}? Libraries reading it lose those titles until it’s back. Nothing on the NAS is deleted.`)) return;
    try {
      await del(`/api/admin/mounts/${m.name}`);
      load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }

  async function removeFolder(path: string) {
    if (!confirm(`Stop sharing ${path}? Libraries reading it lose those titles. Nothing is deleted. Lightcone Server restarts for a few seconds.`)) return;
    try {
      await del(`/api/admin/folders?path=${encodeURIComponent(path)}`);
      folders = folders.filter((f) => f.path !== path);
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }

  // ---- Inbox share
  let sharePw = $state('');
  let sharing = $state(false);
  async function setShare(on: boolean) {
    sharing = true;
    try {
      samba = await post<Samba>('/api/admin/samba', { enabled: on, password: on ? sharePw : null });
      sharePw = '';
      if (on) app.notify('The Inbox share is on.', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      sharing = false;
    }
  }

  // ---- watched folders
  async function saveWatched(list: string[], auto = autoFile) {
    const r = await put<{ watched: string[]; autoFile: boolean }>('/api/admin/watched', { folders: list, autoFile: auto });
    watched = r.watched;
    autoFile = r.autoFile;
  }
</script>

<div class="sp">
  {#if helperError}
    <div transition:fold class="group panel padded"><p class="err">{helperError}</p><p class="dim small">NAS shares and the Inbox share need the host helper that install.sh sets up. Check it with <code>lightcone-server status</code>.</p></div>
  {/if}

  <h3>Uploads</h3>
  <UploadPlace />

  <h3>Access</h3>
  <StorageAccess onchange={load} />

  <h3>NAS and network shares</h3>
  <div class="group panel">
    {#each mounts ?? [] as m (m.name)}
      <div transition:fold class="srow">
        <span class="ico"><Icon name="wifi" size={18} /></span>
        <span class="stext">
          <span>{m.name} {#if m.state !== 'active'}<span transition:fold class="tag bad">{m.state}</span>{/if}{#if m.readOnly}<span transition:fold class="tag">Read only</span>{/if}</span>
          <span class="dim small">{m.kind === 'smb' ? `\\\\${m.server}\\${m.share}` : `${m.server}:${m.share}`} → {m.path}{m.free ? ` · ${fmtBytes(m.free)} free` : ''}</span>
        </span>
        <button class="btn ghost small" onclick={() => removeMount(m)}>Disconnect</button>
      </div>
    {/each}
    {#each own as m (m.path)}
      <div transition:fold class="srow">
        <span class="ico"><Icon name="wifi" size={18} /></span>
        <span class="stext">
          <span translate="no">{m.path} {#if m.readOnly}<span transition:fold class="tag">Read only</span>{/if}</span>
          <span class="dim small">{m.kind === 'smb' ? m.source.replaceAll('/', '\\') : m.source} · mounted by the server itself</span>
        </span>
        <button class="btn ghost small" onclick={() => app.navigate(filesAt(m.path))}>Look inside</button>
      </div>
    {/each}
    <button class="srow" onclick={() => (form = { kind: 'smb', server: '', share: '', name: '', username: '', password: '', readOnly: true })} disabled={!!helperError}>
      <span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>Connect a NAS share</span><span class="dim small">Synology, QNAP, TrueNAS, Unraid, Windows…</span></span>
    </button>
  </div>

  {#if folders.length}
    <h3 transition:fold>Other folders on this server</h3>
    <div transition:fold class="group panel">
      {#each folders as f (f.path)}
        <div transition:fold class="srow">
          <span class="ico"><Icon name="folder" size={18} /></span>
          <span class="stext">
            <span>{f.path} {#if !f.exists}<span in:appear class="tag bad">Missing</span>{:else if !f.readable}<span in:appear class="tag bad">No access</span>{/if}</span>
            <span class="dim small">Shared with Jellyfin and Lightcone Server (added from Libraries)</span>
          </span>
          <button class="btn ghost small" onclick={() => removeFolder(f.path)}>Stop sharing</button>
        </div>
      {/each}
    </div>
  {/if}

  <h3>Inbox share</h3>
  <div class="group panel padded">
    {#if samba?.enabled}
      <p in:appear>On: copy files to <b>\\&lt;this server&gt;\{samba.share}</b> (user <code>{samba.user}</code>) and they’re sorted into the library.</p>
      <button in:appear class="btn" disabled={sharing} onclick={() => setShare(false)}>Turn off</button>
    {:else}
      <p in:appear class="dim">A network folder on this server for copying files in from a PC or Mac. Everything dropped in is sorted like an upload.</p>
      <div in:appear class="pw">
        <input class="input" type="password" bind:value={sharePw} placeholder="Share password (8+ characters)" autocomplete="new-password" />
        <button class="btn primary" disabled={sharing || sharePw.length < 8 || !!helperError} onclick={() => setShare(true)}>{sharing ? 'Turning on…' : 'Turn on'}</button>
      </div>
    {/if}
  </div>

  <h3>Watched folders</h3>
  <div class="group panel">
    {#each watched as w (w)}
      <div transition:fold class="srow">
        <span class="ico"><Icon name="eye" size={18} /></span>
        <span class="stext"><span>{w}</span><span class="dim small">New files here are sorted into the library (moved out of this folder)</span></span>
        <button class="btn ghost small" onclick={() => saveWatched(watched.filter((x) => x !== w))} aria-label="Stop watching"><Icon name="x" size={16} /></button>
      </div>
    {/each}
    <button class="srow" onclick={() => (picking = true)}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>Watch a folder</span><span class="dim small">A download or scanner folder, say</span></span></button>
    <Toggle label="File confident matches automatically" hint="Off: everything waits in Add media for a confirm." checked={autoFile} onchange={(v) => saveWatched(watched, v)} />
  </div>
</div>

<Sheet open={!!form} onclose={() => (form = null)} wide title="Connect a NAS share">
  {#if form}
    <form transition:fold class="sp sheet" onsubmit={addMount}>
      <div class="seg">
        <button type="button" class:on={form.kind === 'smb'} onclick={() => (form!.kind = 'smb')}>SMB (Windows share)</button>
        <button type="button" class:on={form.kind === 'nfs'} onclick={() => (form!.kind = 'nfs')}>NFS</button>
      </div>
      <div class="row2">
        <label class="field"><span class="dim">NAS address</span><input class="input" bind:value={form.server} placeholder="192.168.1.20 or nas.local" autocapitalize="off" spellcheck="false" required /></label>
        <label class="field"><span class="dim">{form.kind === 'smb' ? 'Share' : 'Export path'}</span><input class="input" bind:value={form.share} onblur={suggestName} placeholder={form.kind === 'smb' ? 'Media' : '/volume1/media'} autocapitalize="off" spellcheck="false" required /></label>
      </div>
      {#if form.kind === 'smb'}
        <div transition:fold class="row2">
          <label class="field"><span class="dim">NAS user</span><input class="input" bind:value={form.username} autocapitalize="off" autocomplete="off" placeholder="Empty for guest" /></label>
          <label class="field"><span class="dim">Password</span><input class="input" type="password" bind:value={form.password} autocomplete="off" /></label>
        </div>
      {/if}
      <label class="field"><span class="dim">Name on this server</span><input class="input" bind:value={form.name} placeholder="nas-media" maxlength="32" autocapitalize="off" spellcheck="false" required /></label>
      <Toggle label="Read only" hint="Recommended for media you already sort yourself. Turn it off for uploads, deleting and shrinking on the NAS. You can change it later under Access." checked={form.readOnly} onchange={(v) => (form!.readOnly = v)} />
      <button class="btn primary" disabled={adding || !form.server || !form.share || !form.name}>{adding ? 'Connecting… (can take a minute the first time)' : 'Connect'}</button>
    </form>
  {/if}
</Sheet>

<FolderPicker open={picking} title="Watch a folder" onpick={(p) => { picking = false; if (!watched.includes(p)) saveWatched([...watched, p]); }} onclose={() => (picking = false)} />

<style>
  .sheet {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 0 2px 4px;
  }
  .pw {
    display: flex;
    gap: 10px;
    width: 100%;
    flex-wrap: wrap;
  }
  .pw .input {
    flex: 1;
    min-width: 200px;
  }
</style>
