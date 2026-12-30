<script lang="ts">
  // Settings › Server: the one OpenSubtitles account behind "Find subtitles online".
  import { appear, fold } from '../lib/motion';
  import { onDestroy } from 'svelte';
  import { api, type SubAccount } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import Icon from './Icon.svelte';

  let status = $state<SubAccount | null>(null);
  let username = $state('');
  let password = $state('');
  let busy = $state(false);
  let timer = 0;
  let gone = false;
  onDestroy(() => {
    gone = true;
    clearTimeout(timer);
  });

  async function load() {
    try {
      const before = status?.state;
      status = await api.subAccount();
      if (status.state === 'ready' && before === 'working') {
        password = '';
        app.notify('OpenSubtitles is connected.', 'good');
      }
    } catch {
      // Jellyfin may be restarting: keep what's shown and ask again.
    }
    if (!gone && status?.state === 'working') timer = window.setTimeout(() => load(), 1500);
  }
  void load();

  async function save(e: Event) {
    e.preventDefault();
    busy = true;
    try {
      await api.setSubAccount(username, password);
      status = { state: 'working', step: 'Getting ready…' };
      await load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function remove() {
    if (!confirm('Disconnect OpenSubtitles? Nobody can search for subtitles until it’s connected again.')) return;
    try {
      status = await api.clearSubAccount();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
</script>

<h3>Online subtitles</h3>
<div class="group panel">
  {#if status?.state === 'ready'}
    <div in:appear class="srow">
      <span class="ico ok"><Icon name="check" size={18} /></span>
      <span class="stext"><span>OpenSubtitles connected</span><span class="dim small">Signed in as {status.username}.</span></span>
      <button class="btn ghost small" onclick={remove}>Disconnect</button>
    </div>
  {:else if status?.state === 'working'}
    <div in:appear class="srow">
      <span class="ico"><Icon name="refresh" size={18} /></span>
      <span class="stext"><span>{status.step}</span></span>
    </div>
  {:else if status}
    <form in:appear onsubmit={save}>
      <p>Connect an OpenSubtitles account and everyone can find subtitles while watching.</p>
      <ol class="dim">
        <li><span>Make a free account at</span> <a href="https://www.opensubtitles.com/users/sign_up" target="_blank" rel="noopener" translate="no">opensubtitles.com</a></li>
        <li>Sign in with its user name and password here.</li>
      </ol>
      {#if status.error}<p transition:fold class="err" role="alert">{status.error}</p>{/if}
      <input class="input" bind:value={username} placeholder="OpenSubtitles user name" autocomplete="off" autocapitalize="off" spellcheck="false" aria-label="OpenSubtitles user name" />
      <input class="input" type="password" bind:value={password} placeholder="OpenSubtitles password" autocomplete="off" aria-label="OpenSubtitles password" />
      <button class="btn primary" disabled={busy || !username.trim() || !password}>Connect</button>
      <p class="dim small">Jellyfin restarts once while this is set up, so anything playing may stop. It takes about a minute.</p>
    </form>
  {/if}
</div>

<style>
  .ok { color: var(--good, #3fbf8a); }
  .err { color: var(--bad, #ff6b6b); }
  form {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 12px;
    padding: 16px;
  }
  form p { margin: 0; line-height: 1.45; }
  ol { margin: 0; padding-left: 20px; font-size: 14px; line-height: 1.6; }
</style>
