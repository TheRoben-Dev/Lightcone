<script lang="ts">
  // What one library does by itself: previews, noticing new files, and where film details come from.
  import { appear, fold } from '../lib/motion';
  import { get, post, put } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import Choice from './Choice.svelte';
  import Sheet from './Sheet.svelte';
  import Toggle from './Toggle.svelte';

  type Source = { name: string; on: boolean };
  type Options = { previews: boolean; watch: boolean; group?: boolean | null; refreshDays: number; filePictures: boolean; sources: Source[] };
  let { library, onclose }: { library: { name: string; type?: string | null; network: boolean } | null; onclose: () => void } = $props();

  let o = $state<Options | null>(null);
  let trouble = $state('');
  /** Turned off, Jellyfin goes on noticing files until it starts again. Turned on, it begins right away. */
  let restart = $state(false);
  let asked = false;
  const path = $derived(library ? `/api/admin/libraries/${encodeURIComponent(library.name)}/options` : '');
  $effect(() => {
    if (!path) return;
    const at = path;
    o = null;
    trouble = '';
    restart = asked = false;
    get<Options>(at).then((r) => { if (at === path) o = r; }).catch((e) => { if (at === path) trouble = (e as Error).message; });
  });
  let saving = Promise.resolve();
  /** One after the other, so that a quick second change can't be overtaken by the first. */
  function save(change: Partial<Options>) {
    if (!o) return;
    const before = $state.snapshot(o), at = path;
    o = { ...o, ...change };
    if (change.watch != null) restart = !change.watch;
    saving = saving.then(async () => {
      try {
        await put(at, change);
      } catch (e) {
        if (at === path) o = before;
        app.notify((e as Error).message, 'error');
      }
    });
  }
  const on = $derived(o?.sources.filter((s) => s.on) ?? []);
  function first(name: string) {
    save({ sources: [...o!.sources.filter((s) => s.name === name), ...o!.sources.filter((s) => s.name !== name)] });
  }
  async function restartNow() {
    if (!confirm('Restart Jellyfin? It’s away for up to a minute, and it stops what people are watching now.')) return;
    asked = true;
    try {
      await saving;
      await post('/api/admin/jellyfin/restart');
      restart = false;
      app.notify('Jellyfin is restarting. It’s usually back within a minute.', 'good');
    } catch (e) {
      asked = false;
      app.notify((e as Error).message, 'error');
    }
  }
  const names: Record<string, string> = { TheMovieDb: 'TMDB', 'The Open Movie Database': 'OMDb', TheTVDB: 'TheTVDB' };
  const about: Record<string, string> = { TheMovieDb: 'Plots, cast and artwork', 'The Open Movie Database': 'Short plots and IMDb ratings' };
  const days = [0, 30, 60, 90].map((v) => ({ value: v, label: v ? `Every ${v} days` : 'Never' }));
</script>

<Sheet open={!!library} {onclose} title={`${library?.name ?? ''} options`}>
  <div class="sp box">
    {#if trouble}<p class="err">{trouble}</p>
    {:else if !o}<div class="group panel skeleton wait"></div>
    {:else}
      <div in:appear class="group panel">
        <Toggle label="Seek bar previews" hint="Small pictures of the film while you look for a moment. Made at night for new files, which takes the processor a while." checked={o.previews} onchange={(v) => save({ previews: v })} />
        <Toggle label="Notice new files by itself" hint={library?.network ? 'Works for disks in this server. Most NAS folders don’t tell it about new files, so there the library scan finds them.' : 'Files that appear in its folders show up within a few minutes. Without this, the library scan finds them.'} checked={o.watch} onchange={(v) => save({ watch: v })} />
        {#if restart}
          <div transition:fold class="srow"><span class="stext"><span class="dim small wrap">Jellyfin goes on noticing them until it restarts.</span></span><button class="btn small" disabled={asked} onclick={restartNow}>Restart now</button></div>
        {/if}
        {#if o.group != null}<Toggle label="Group film series" hint="Films of the same series get a collection when they’re scanned." checked={o.group} onchange={(v) => save({ group: v })} />{/if}
      </div>
      <h3>Film details</h3>
      <div class="group panel">
        {#each [...o.sources].sort((a, b) => a.name.localeCompare(b.name)) as s (s.name)}
          <Toggle label={names[s.name] ?? s.name} hint={about[s.name] ?? 'Looks titles up online'} checked={s.on} onchange={(v) => save({ sources: o!.sources.map((x) => (x.name === s.name ? { ...x, on: v } : x)) })} />
        {/each}
        {#if on.length > 1}<div transition:fold><Choice label="Ask first" value={on[0].name} options={on.map((s) => ({ value: s.name, label: names[s.name] ?? s.name }))} onchange={first} hint="The others fill in what it doesn’t know." /></div>{/if}
        <Toggle label="Pictures from the video" hint="A still from the file itself when nobody has a picture of it." checked={o.filePictures} onchange={(v) => save({ filePictures: v })} />
        <Choice label="Look them up again" value={o.refreshDays} options={days.some((d) => d.value === o!.refreshDays) ? days : [...days, { value: o.refreshDays, label: `Every ${o.refreshDays} days` }]} onchange={(v) => save({ refreshDays: v })} hint="New ratings, posters and cast for titles you already have." />
      </div>
      {#if !o.sources.some((s) => s.on)}<p transition:fold class="dim small">With everything off, new titles get no plot, cast or poster from the internet.</p>{/if}
      <p class="dim small">This counts for titles found from now on. What you already have stays as it is.</p>
    {/if}
  </div>
</Sheet>

<style>
  .box p { margin: 0 4px 10px; line-height: 1.45; }
  .wait { height: 300px; }
  .wrap { white-space: normal; line-height: 1.4; }
</style>
