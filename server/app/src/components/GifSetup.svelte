<script lang="ts">
  // Settings › Server: the KLIPY key that turns on GIFs in Messages and watch parties. Tried from here, as it is pages that use it.
  import { appear } from '../lib/motion';
  import { del, post } from '../lib/api';
  import { gifs } from '../lib/gifs.svelte';
  import { app } from '../lib/store.svelte';
  import Icon from './Icon.svelte';

  let key = $state('');
  let busy = $state(false);
  void gifs.load();

  async function save(e: Event) {
    e.preventDefault();
    busy = true;
    try {
      await gifs.test(key.trim());
      gifs.key = (await post<{ key: string | null }>('/api/admin/gifs', { key })).key;
      key = '';
      app.notify('GIFs are on.', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function remove() {
    if (!confirm('Turn GIFs off? You need the key again to turn them back on.')) return;
    gifs.key = (await del<{ key: string | null }>('/api/admin/gifs')).key;
  }
</script>

<h3>GIFs</h3>
<div class="group panel">
  {#if gifs.key}
    <div in:appear class="srow">
      <span class="ico ok"><Icon name="check" size={18} /></span>
      <span class="stext"><span>KLIPY connected</span><span class="dim small">People can send GIFs in Messages and in watch parties.</span></span>
      <button class="btn ghost small" onclick={remove}>Disconnect</button>
    </div>
  {:else if gifs.key === null}
    <form in:appear onsubmit={save}>
      <p>Paste a free KLIPY key and Messages and the chat in watch parties get a GIF button. Searches and pictures go straight between each person’s browser and KLIPY.</p>
      <ol class="dim">
        <li><span>Log in at</span> <a href="https://partner.klipy.com/" target="_blank" rel="noopener" translate="no">partner.klipy.com</a></li>
        <li>Open API Keys and add a platform.</li>
        <li>Copy its key. It allows 100 searches an hour; you can ask for more there for free.</li>
      </ol>
      <input class="input" type="password" bind:value={key} placeholder="KLIPY key" autocomplete="off" autocapitalize="off" spellcheck="false" aria-label="KLIPY key" />
      <button class="btn primary" disabled={busy || !key.trim()}>{busy ? 'Checking…' : 'Connect'}</button>
    </form>
  {/if}
</div>

<style>
  .ok { color: var(--good, #3fbf8a); }
  form { display: flex; flex-direction: column; align-items: flex-start; gap: 12px; padding: 16px; }
  form p { margin: 0; line-height: 1.45; }
  ol { margin: 0; padding-left: 20px; font-size: 14px; line-height: 1.6; }
</style>
