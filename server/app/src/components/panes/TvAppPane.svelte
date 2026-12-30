<script lang="ts">
  // Settings > TV app: the shell's version, its own updates (test builds optional) and the server it
  // connects to.
  import { appear, fold } from '../../lib/motion';
  import { onMount } from 'svelte';
  import { tv } from '../../lib/tv';
  import { shellUpdates } from '../../lib/tv/update.svelte';
  import Toggle from '../Toggle.svelte';
  import Icon from '../Icon.svelte';

  const u = $derived(shellUpdates.state);
  const name = $derived(tv.platform === 'androidtv' ? 'Lightcone for Android TV' : tv.platform === 'tizen' ? 'Lightcone for Samsung TV' : 'Lightcone TV');

  onMount(() => {
    if (shellUpdates.supported && !u) void shellUpdates.check();
  });
</script>

<div class="group panel padded">
  <p><b>{name}</b> {tv.shell?.version ?? ''}</p>
  {#if shellUpdates.supported}
    {#if u?.checking}
      <p in:appear class="dim">Checking for updates…</p>
    {:else if u?.error}
      <p in:appear class="dim">Couldn’t check for updates: {u.error}</p>
    {:else if u?.available}
      <p in:appear>Version {u.latest} is ready.</p>
      {#if u.notes}<p transition:fold class="dim small notes">{u.notes}</p>{/if}
    {:else if u}
      <p in:appear class="dim">Up to date.</p>
    {/if}
    <div in:appear class="btns">
      {#if u?.available}
        <button transition:fold class="btn primary" onclick={() => shellUpdates.install()} disabled={u.installing}><Icon name="update" size={18} />{u.installing ? 'Downloading…' : 'Update now'}</button>
      {/if}
      <button class="btn" onclick={() => shellUpdates.check()} disabled={u?.checking}>Check for updates</button>
    </div>
  {:else}
    <p in:appear class="dim">This TV app is updated through its install method.</p>
  {/if}
</div>
{#if shellUpdates.supported}
  <div transition:fold class="group panel">
    <Toggle label="Test builds" hint="Get new features early. Test builds can have rough edges." checked={!!u?.test} onchange={(v) => shellUpdates.setTest(v)} />
  </div>
{/if}
{#if tv.shell?.settings}
  <div transition:fold class="group panel padded">
    <p class="dim">The TV connects to this Lightcone Server. Change it if the server moved or you use Tailscale away from home.</p>
    <button class="btn" onclick={() => tv.shell?.settings?.()}><Icon name="server" size={18} />Change server</button>
  </div>
{/if}

<style>
  .group { margin-bottom: 16px; overflow: hidden; }
  .group.padded { padding: 16px; display: flex; flex-direction: column; gap: 12px; align-items: flex-start; }
  .group.padded p { margin: 0; line-height: 1.45; }
  .small { font-size: 13px; }
  .notes { white-space: pre-line; }
  .btns { display: flex; gap: 10px; flex-wrap: wrap; }
</style>
