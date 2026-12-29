<script lang="ts">
  // Save a film or an episode as a file on this device: the original, or a smaller MP4 that any
  // phone or tablet plays. The browser does the downloading.
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  const item = $derived(app.downloading);
  const choices = [
    { id: 'original', label: 'Original file', hint: 'Best picture and every track; needs a player like VLC if it’s an MKV.' },
    { id: '8000', label: 'High · 1080p MP4', hint: 'About 3.6 GB an hour. Plays anywhere.' },
    { id: '4000', label: 'Medium · 720p MP4', hint: 'About 1.8 GB an hour.' },
    { id: '2000', label: 'Small · 720p MP4', hint: 'About 0.9 GB an hour, for phones.' },
  ];
  function get(quality: string) {
    if (!item) return;
    sound.play('confirm');
    const a = document.createElement('a');
    a.href = `/api/download?id=${encodeURIComponent(item.id)}&quality=${quality}`;
    a.download = '';
    document.body.appendChild(a);
    a.click();
    a.remove();
    app.notify('The download starts in your browser.', 'good');
    app.downloading = null;
  }
</script>

<Sheet open={!!item} onclose={() => (app.downloading = null)} title="Download">
  {#if item}
    <p class="dim what" translate="no">{item.kind === 'episode' ? `${item.parentTitle} · S${item.season ?? '?'} E${item.index ?? '?'} · ${item.title}` : item.title}</p>
    {#each item.kind === 'track' ? choices.slice(0, 1) : choices as c}
      <button class="opt" onclick={() => get(c.id)}>
        <span class="st"><span>{c.label}</span><span class="dim small">{c.hint}</span></span>
        <Icon name="download" size={19} />
      </button>
    {/each}
  {/if}
</Sheet>

<style>
  .what { margin: 0 12px 10px; }
  .opt { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 62px; padding: 8px 12px; border-radius: var(--radius); text-align: left; }
  .opt:hover { background: var(--panel-hi); }
  .opt :global(svg) { color: var(--accent-text); flex: none; }
  .st { flex: 1; display: flex; flex-direction: column; gap: 2px; }
  .small { font-size: 13px; }
</style>
