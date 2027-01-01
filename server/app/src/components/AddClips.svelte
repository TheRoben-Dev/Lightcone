<script lang="ts">
  // Sharing clips from this device: the file picker, dropping files on the page, and the sheet with
  // title, game and who sees them. Used by Clips and Social.
  import { appear, fold } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import { clipView as v, NO_GAME, clipQueue, clipsApi, type ClipSend } from '../lib/clips.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let input = $state<HTMLInputElement | null>(null);
  let adding = $state<{ file: File; title: string }[]>([]);
  let game = $state('');
  let hide = $state(false);
  let over = $state(false);
  /** Opens the file picker. */
  export const choose = () => input?.click();

  // Social opens without the list of clips, so what may be sent is asked for here.
  if (!v.info && app.clips) clipsApi.list().then(({ clips, ...info }) => { v.all ??= clips; v.info ??= info; }).catch(() => {});

  function pick(files: FileList | null | undefined) {
    const info = v.info;
    if (!files?.length || !info?.mayShare) return;
    const ok: typeof adding = [];
    for (const file of Array.from(files)) {
      const dot = file.name.lastIndexOf('.');
      if (!info.extensions.includes(file.name.slice(dot).toLowerCase())) app.notify(`${file.name} isn’t a video.`, 'error');
      else if (file.size > info.maxBytes) app.notify(`${file.name} is over the ${fmtBytes(info.maxBytes)} limit.`, 'error');
      else ok.push({ file, title: file.name.slice(0, dot) });
    }
    adding = ok;
    game = v.game === NO_GAME ? '' : v.game;
    hide = false;
    if (input) input.value = '';
  }
  function share(e: Event) {
    e.preventDefault();
    clipQueue.add(adding.map((a) => ({ ...a, game, hide })));
    adding = [];
  }
  const pct = (s: ClipSend) => Math.round((s.sent / Math.max(1, s.file.size)) * 100);
</script>

<svelte:window
  ondragover={(e) => { if (v.info?.mayShare && e.dataTransfer?.types.includes('Files')) { e.preventDefault(); over = true; } }}
  ondragleave={(e) => { if (!e.relatedTarget) over = false; }}
  ondrop={(e) => { if (over) { e.preventDefault(); over = false; pick(e.dataTransfer?.files); } }}
/>

<input bind:this={input} type="file" accept="video/*,.mkv,.ts,.m2ts,.mts,.flv" multiple hidden onchange={() => pick(input?.files)} />

{#if clipQueue.list.length}
  <div transition:fold class="queue panel">
    {#each clipQueue.list as s (s.key)}
      <div transition:fold class="q">
        <span class="qt">
          <span class="name" translate="no">{s.title || s.file.name}</span>
          {#if s.state === 'failed'}<span in:appear class="bad small">{s.error}</span>
          {:else}<span in:appear class="meter"><i style="width: {pct(s)}%"></i></span>{/if}
        </span>
        {#if s.state === 'failed'}<button in:appear class="btn ghost small" onclick={() => clipQueue.retry(s)}>Try again</button>
        {:else}<span in:appear class="dim small num">{s.state === 'queued' ? 'Waiting' : `${pct(s)}%`}</span>{/if}
        <button class="btn round ghost" onclick={() => clipQueue.cancel(s)} aria-label="Cancel {s.title}"><Icon name="x" size={18} /></button>
      </div>
    {/each}
  </div>
{/if}

{#if over}<div transition:fold class="drop"><span>Drop to share</span></div>{/if}

<Sheet open={adding.length > 0} onclose={() => (adding = [])} title={adding.length === 1 ? 'Share a clip' : `Share ${adding.length} clips`}>
  <form class="form" onsubmit={share}>
    {#each adding as a}
      <label><span class="dim">{adding.length === 1 ? 'Title' : a.file.name}</span><input class="input" maxlength="140" bind:value={a.title} /></label>
    {/each}
    <label><span class="dim">Game</span><input class="input" maxlength="80" list="add-games" bind:value={game} placeholder="Optional" /></label>
    <datalist id="add-games">{#each v.games as g}<option value={g.name}></option>{/each}</datalist>
    <div class="who" role="group" aria-label="Who can see it">
      <button type="button" class:on={!hide} aria-pressed={!hide} onclick={() => (hide = false)}><Icon name="people" size={18} />Public</button>
      <button type="button" class:on={hide} aria-pressed={hide} onclick={() => (hide = true)}><Icon name="lock" size={18} />Private</button>
    </div>
    {#key hide}<p in:appear class="dim whonote">{hide ? 'Only you will see it. You can make it public later.' : 'Everyone who can see your page will see it. You can make it private later.'}</p>{/key}
    <button class="btn primary">{hide ? 'Add as private' : 'Share'}</button>
  </form>
</Sheet>

<style>
  .queue { margin: 0 var(--gutter) 18px; padding: 4px 6px 4px 14px; }
  .q { display: flex; align-items: center; gap: 10px; min-height: 58px; }
  .qt { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; font-size: 15px; }
  .small { font-size: 13px; }
  .btn.small { min-height: 38px; padding: 0 12px; font-size: 14px; }
  .num { font-variant-numeric: tabular-nums; }
  .bad { color: var(--bad); }
  .meter { height: 5px; border-radius: 3px; background: var(--panel-hi); overflow: hidden; }
  .meter i { display: block; height: 100%; background: var(--accent); transition: width 0.3s; }
  .form { display: grid; gap: 14px; }
  .who { display: grid; grid-template-columns: 1fr 1fr; gap: 3px; padding: 3px; border-radius: var(--radius); background: var(--panel-hi); }
  .who button { display: flex; align-items: center; justify-content: center; gap: 8px; min-height: 42px; border-radius: calc(var(--radius) - 2px); font-size: 15px; font-weight: 600; color: var(--dim); transition: background-color 0.25s, color 0.25s; }
  .who button.on { background: var(--text); color: var(--bg); }
  .whonote { margin: -6px 4px 0; font-size: 13px; line-height: 1.4; }
  .form label { display: grid; gap: 6px; font-size: 13px; min-width: 0; }
  .form label span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .drop { position: fixed; inset: 0; z-index: 80; display: grid; place-items: center; pointer-events: none; background: color-mix(in srgb, var(--bg) 78%, transparent); font-size: 24px; font-weight: 700; animation: fade 0.2s; }
</style>
