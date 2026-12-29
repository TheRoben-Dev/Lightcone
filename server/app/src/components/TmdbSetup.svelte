<script lang="ts">
  // Settings › Server: the one TMDB key that lets everyone search and browse titles.
  import { api } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  let ready = $state<boolean | null>(null);
  let key = $state('');
  let busy = $state(false);
  api.discover().then((d) => (ready = d.ready)).catch(() => {});

  async function save(e: Event) {
    e.preventDefault();
    busy = true;
    try {
      ready = (await api.setTmdbKey(key)).ready;
      key = '';
      sound.play('success');
      app.notify('The movie database is connected.', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function remove() {
    if (!confirm('Disconnect the movie database? Search goes back to this library only.')) return;
    ready = (await api.clearTmdbKey()).ready;
  }
</script>

<h3>Movie database</h3>
<div class="group panel">
  {#if ready}
    <div class="srow">
      <span class="ico ok"><Icon name="check" size={18} /></span>
      <span class="stext"><span>TMDB connected</span><span class="dim small">Search finds any movie, show or anime.</span></span>
      <button class="btn ghost small" onclick={remove}>Disconnect</button>
    </div>
  {:else if ready === false}
    <form onsubmit={save}>
      <p>Paste a free TMDB key and Search finds any movie, show or anime, not just what’s on this server.</p>
      <ol class="dim">
        <li>Make an account at themoviedb.org.</li>
        <li>Open <a href="https://www.themoviedb.org/settings/api" target="_blank" rel="noopener">Settings › API</a> there and ask for a personal key.</li>
        <li>Copy the API Key or the API Read Access Token.</li>
      </ol>
      <input class="input" type="password" bind:value={key} placeholder="TMDB key" autocomplete="off" autocapitalize="off" spellcheck="false" aria-label="TMDB key" />
      <button class="btn primary" disabled={busy || !key.trim()}>{busy ? 'Checking…' : 'Connect'}</button>
    </form>
  {/if}
</div>

<style>
  .ok { color: var(--good, #3fbf8a); }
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
