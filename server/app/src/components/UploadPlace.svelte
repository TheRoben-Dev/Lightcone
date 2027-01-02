<script lang="ts">
  // Where uploads go: one disk, share or folder for everyone. Lightcone makes an Uploads folder there, with
  // Movies and Shows inside, and adds those to the libraries. Without it, whoever uploads picks a library folder.
  import { onMount } from 'svelte';
  import { appear, fold } from '../lib/motion';
  import { get, put } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { fmtBytes, type UploadHome } from '../lib/uploads.svelte';
  import { filesAt } from '../lib/storage';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';
  import FolderPicker from './FolderPicker.svelte';

  type Spot = { path: string; free?: number | null; network: boolean };
  let at = $state.raw<{ home?: UploadHome | null; suggestions: Spot[] } | null>(null);
  let failed = $state('');
  let choosing = $state(false);
  let picking = $state(false);
  let busy = $state('');

  onMount(async () => {
    try {
      at = await get('/api/admin/uploads');
    } catch (e) {
      failed = (e as Error).message;
    }
  });
  const home = $derived(at?.home ?? null);
  const spots = $derived(at?.suggestions.filter((s) => s.path !== home?.folder) ?? []);

  async function use(folder: string | null) {
    picking = false;
    busy = folder ?? 'none';
    try {
      at = await put('/api/admin/uploads', { folder });
      failed = '';
      choosing = false;
      app.notify(at?.home ? `Uploads go to ${at.home.folder} from now on.` : 'Whoever uploads picks a library folder again.', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = '';
    }
  }
</script>

<div class="group panel">
  {#if at || failed}
    <button in:appear class="srow" onclick={() => (choosing = true)}>
      <span class="ico"><Icon name={home?.network ? 'wifi' : home ? 'disk' : 'upload'} size={18} /></span>
      <span class="stext">
        {#if home}
          <span class="path" translate="no">{home.folder} {#if home.state !== 'ok'}<span in:appear class="tag bad">{home.state === 'offline' ? 'Not connected' : home.state === 'readonly' ? 'Read only' : 'Missing'}</span>{/if}</span>
          <span class="dim small">{home.text ?? `Everyone’s uploads go here, sorted into movies and shows${home.free != null ? ` · ${fmtBytes(home.free)} free` : ''}`}</span>
        {:else}
          <span>Choose where uploads go</span>
          <span class="dim small">{failed || 'Now whoever uploads picks one of the library folders'}</span>
        {/if}
      </span>
      <Icon name="forward" size={16} />
    </button>
  {:else}
    <div class="srow"><span class="dim small">Looking…</span></div>
  {/if}
</div>
{#if home?.systemDisk}<p transition:fold class="warn small note">This is on the server’s system disk. If uploads fill it, the server stops working. Pick another drive if you have one.</p>{/if}

<Sheet open={choosing && !picking} onclose={() => (choosing = false)} title="Where uploads go">
  <div class="sp sheet">
    <p class="dim small">Lightcone makes an Uploads folder in the place you pick, unless there is one, with Movies and Shows inside, and adds both to your libraries. Nothing you already have is moved.</p>
    <div class="group panel">
      {#each spots as s (s.path)}
        <button transition:fold class="srow" disabled={!!busy} onclick={() => use(s.path)}>
          <span class="ico"><Icon name={s.network ? 'wifi' : 'disk'} size={18} /></span>
          <span class="stext"><span class="path" translate="no">{s.path}</span><span class="dim small">{busy === s.path ? 'Setting it up…' : `${s.network ? 'Network share' : 'Disk in this server'}${s.free != null ? ` · ${fmtBytes(s.free)} free` : ''}`}</span></span>
        </button>
      {/each}
      <button class="srow" disabled={!!busy} onclick={() => (picking = true)}>
        <span class="ico"><Icon name="folder" size={18} /></span>
        <span class="stext"><span>Another place</span><span class="dim small">{busy && busy !== 'none' && !spots.some((s) => s.path === busy) ? 'Setting it up…' : 'Look through the disks and shares'}</span></span>
        <Icon name="forward" size={16} />
      </button>
    </div>
    {#if home}
      <div transition:fold class="btns">
        {#if home.state !== 'offline'}<button class="btn" onclick={() => app.navigate(filesAt(home.folder))}><Icon name="folder" size={18} />Look inside</button>{/if}
        <button class="btn ghost" disabled={!!busy} onclick={() => use(null)}>Let whoever uploads choose</button>
      </div>
      <p class="dim small">If you change this, what was uploaded before stays where it is and stays in your libraries.</p>
    {/if}
  </div>
</Sheet>
<FolderPicker open={picking} title="Where uploads go" onpick={use} onclose={() => (picking = false)} />

<style>
  .srow .path {
    white-space: normal;
    overflow-wrap: anywhere;
  }
  .sheet {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 0 2px 4px;
  }
  .sheet p {
    margin: 0;
    line-height: 1.45;
  }
  .btns {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
  }
</style>
