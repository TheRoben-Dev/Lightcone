<script lang="ts">
  // Add media: drop files (or a whole season folder) and they go up to the server's Inbox. The server
  // works out what each one is, names it the way Jellyfin likes and files it into the library. Files
  // it isn't sure about wait here for a quick confirm.
  import { onDestroy } from 'svelte';
  import { get, post, del } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import { uploads, fmtBytes, type Upload } from '../lib/uploads.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';

  type Guess = { kind: 'movie' | 'episode'; title: string; year?: number | null; season?: number | null; episode?: number | null; quality?: string | null };
  type Candidate = { name: string; year?: number | null; overview?: string | null; image?: string | null; tmdbId?: string | null; tvdbId?: string | null; imdbId?: string | null };
  type Entry = { id: string; name: string; size: number; added: string; status: 'waiting' | 'review' | 'filed' | 'failed'; guess?: Guess | null; candidates?: Candidate[] | null; message?: string | null; target?: string | null; duplicate: boolean };
  type Inbox = { entries: Entry[]; watched?: string[] | null; autoFile: boolean; inbox?: string | null; free: number };

  let inbox = $state<Inbox | null>(null);
  let dragging = $state(false);
  let fileInput: HTMLInputElement;
  let folderInput: HTMLInputElement;
  let samba = $state<{ enabled: boolean; active: boolean; share: string } | null>(null);

  async function load() {
    try {
      inbox = await get<Inbox>('/api/media/inbox');
    } catch {
      /* offline for a moment; the next tick tries again */
    }
  }
  load();
  if (app.isAdmin) get<{ enabled: boolean; active: boolean; share: string }>('/api/admin/samba').then((s) => (samba = s)).catch(() => {});
  const timer = setInterval(load, 4000);
  onDestroy(() => clearInterval(timer));

  const review = $derived(inbox?.entries.filter((e) => e.status === 'review' || e.status === 'failed') ?? []);
  const sorting = $derived(inbox?.entries.filter((e) => e.status === 'waiting') ?? []);
  const filed = $derived(inbox?.entries.filter((e) => e.status === 'filed' && e.message !== 'Ignored').slice(0, 30) ?? []);

  function pick(files: FileList | null) {
    if (!files?.length) return;
    sound.play('confirm');
    uploads.add(files);
  }
  function onDrop(e: DragEvent) {
    e.preventDefault();
    dragging = false;
    pick(e.dataTransfer?.files ?? null);
  }

  const pct = (u: Upload) => (u.size ? Math.floor((u.sent / u.size) * 100) : 0);
  const eta = (u: Upload) => {
    if (!u.rate) return '';
    const s = (u.size - u.sent) / u.rate;
    return s > 3600 ? `${Math.floor(s / 3600)} h ${Math.round((s % 3600) / 60)} min left` : s > 90 ? `${Math.round(s / 60)} min left` : `${Math.max(1, Math.round(s))} s left`;
  };

  // ---- fixing one file
  let fixing = $state<Entry | null>(null);
  let fKind = $state<'movie' | 'episode'>('movie');
  let fTitle = $state('');
  let fYear = $state('');
  let fSeason = $state('');
  let fEpisode = $state('');
  let fResults = $state<Candidate[]>([]);
  let fPick = $state<Candidate | null>(null);
  let fBusy = $state(false);
  let fSearched = $state(false);

  function openFix(e: Entry) {
    fixing = e;
    fKind = e.guess?.kind ?? 'movie';
    fTitle = e.guess?.title ?? e.name.replace(/\.[^.]+$/, '');
    fYear = e.guess?.year ? String(e.guess.year) : '';
    fSeason = String(e.guess?.season ?? 1);
    fEpisode = String(e.guess?.episode ?? 1);
    fResults = e.candidates ?? [];
    fPick = fResults[0] ?? null;
    fSearched = false;
  }
  async function search() {
    fBusy = true;
    try {
      fResults = await post<Candidate[]>('/api/media/inbox/search', { name: fTitle, year: fYear ? Number(fYear) : null, kind: fKind });
      fPick = fResults[0] ?? null;
      fSearched = true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      fBusy = false;
    }
  }
  async function file(mode = '') {
    if (!fixing) return;
    fBusy = true;
    try {
      const r = await post<{ status: string; message?: string }>(`/api/media/inbox/${fixing.id}/file`, {
        kind: fKind,
        title: fPick?.name || fTitle,
        year: fPick?.year ?? (fYear ? Number(fYear) : null),
        season: fKind === 'episode' ? Number(fSeason) || 1 : null,
        episode: fKind === 'episode' ? Number(fEpisode) || 1 : null,
        pick: fPick,
        mode,
      });
      if (r.status === 'filed') {
        sound.play('success');
        app.notify('Filed. It shows up in your library in a minute.', 'good');
        fixing = null;
      } else {
        app.notify(r.message ?? 'Still needs a look.', 'error');
        if (fixing) fixing = { ...fixing, duplicate: r.message?.startsWith('Already') ?? false, message: r.message ?? null };
      }
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      fBusy = false;
    }
  }
  async function discard(e: Entry) {
    if (!confirm(`Remove ${e.name} from the Inbox? The file is deleted.`)) return;
    await del(`/api/media/inbox/${e.id}`);
    fixing = null;
    load();
  }
</script>

<PageHeader title="Add media" />

<div class="wrap">
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div
    class="drop panel"
    class:over={dragging}
    ondragover={(e) => { e.preventDefault(); dragging = true; }}
    ondragleave={() => (dragging = false)}
    ondrop={onDrop}
  >
    <div class="cone" aria-hidden="true"></div>
    <Icon name="upload" size={34} />
    <h2>Drop movies and episodes here</h2>
    <p class="dim">Lightcone recognises each file, names it properly and puts it in Movies or Shows. Big files are fine: an upload picks up where it stopped.</p>
    <div class="btns">
      <button class="btn primary" onclick={() => fileInput.click()}><Icon name="plus" size={18} />Choose files</button>
      <button class="btn" onclick={() => folderInput.click()}><Icon name="folder" size={18} />Choose a folder</button>
    </div>
    <input bind:this={fileInput} type="file" multiple accept="video/*,.mkv,.avi,.m2ts,.ts,.srt,.ass,.vtt,.sub,.idx" hidden onchange={(e) => { pick((e.target as HTMLInputElement).files); (e.target as HTMLInputElement).value = ''; }} />
    <input bind:this={folderInput} type="file" webkitdirectory hidden onchange={(e) => { pick((e.target as HTMLInputElement).files); (e.target as HTMLInputElement).value = ''; }} />
    {#if inbox}<p class="free dim">{fmtBytes(inbox.free)} free on the server</p>{/if}
  </div>

  {#if uploads.list.length}
    <h3 class="label dim">Uploading</h3>
    <div class="group panel">
      {#each uploads.list as u (u.key)}
        <div class="row">
          <span class="ico"><Icon name={u.state === 'done' ? 'check' : u.state === 'failed' ? 'x' : 'upload'} size={18} /></span>
          <span class="text">
            <span class="name">{u.name}</span>
            <span class="dim small">
              {#if u.state === 'uploading'}{fmtBytes(u.sent)} of {fmtBytes(u.size)} · {eta(u)}
              {:else if u.state === 'queued'}Waiting · {fmtBytes(u.size)}
              {:else if u.state === 'done'}Uploaded, sorting it now
              {:else}{u.error}{/if}
            </span>
            {#if u.state === 'uploading' || u.state === 'queued'}
              <span class="bar"><i style="width: {pct(u)}%"></i></span>
            {/if}
          </span>
          {#if u.state === 'failed'}
            <button class="btn small" onclick={() => uploads.retry(u)}>Retry</button>
          {:else if u.state !== 'done'}
            <button class="btn ghost small" onclick={() => uploads.cancel(u)} aria-label="Cancel">Cancel</button>
          {/if}
        </div>
      {/each}
      {#if uploads.list.some((u) => u.state === 'done')}
        <button class="linkrow dim" onclick={() => uploads.clearDone()}>Clear finished</button>
      {/if}
    </div>
  {/if}

  {#if review.length}
    <h3 class="label dim">Needs a look</h3>
    <div class="group panel">
      {#each review as e (e.id)}
        <button class="row tap" onclick={() => openFix(e)}>
          <span class="ico warn"><Icon name="wand" size={18} /></span>
          <span class="text">
            <span class="name">{e.name}</span>
            <span class="dim small">{e.message ?? (e.guess ? `Is this ${e.guess.title}${e.guess.year ? ` (${e.guess.year})` : ''}?` : 'Not sure what this is.')}</span>
          </span>
          <Icon name="forward" size={16} />
        </button>
      {/each}
    </div>
  {/if}

  {#if sorting.length}
    <h3 class="label dim">Sorting</h3>
    <div class="group panel">
      {#each sorting as e (e.id)}
        <div class="row">
          <span class="ico spin"><Icon name="refresh" size={18} /></span>
          <span class="text"><span class="name">{e.name}</span><span class="dim small">{fmtBytes(e.size)} · finding out what it is</span></span>
        </div>
      {/each}
    </div>
  {/if}

  {#if filed.length}
    <h3 class="label dim">Recently added</h3>
    <div class="group panel">
      {#each filed as e (e.id)}
        <div class="row">
          <span class="ico good"><Icon name="check" size={18} /></span>
          <span class="text"><span class="name">{e.target ?? e.name}</span><span class="dim small">{new Date(e.added).toLocaleString()}</span></span>
        </div>
      {/each}
    </div>
  {/if}

  {#if samba?.enabled || app.isAdmin}
  <h3 class="label dim">Other ways in</h3>
  <div class="group panel padded">
    {#if samba?.enabled}
      <p><b>From a computer on your network:</b> open the <b>{samba.share}</b> share on this server and copy files in. They’re sorted the same way.</p>
    {:else if app.isAdmin}
      <p class="dim">Prefer copying over the network? Turn on the Inbox share in <button class="inline" onclick={() => app.navigate('/settings/storage')}>Settings › Storage</button>.</p>
    {/if}
    {#if app.isAdmin}
      <p class="dim">Already have a media folder or a NAS? Add it as a library folder in <button class="inline" onclick={() => app.navigate('/settings/libraries')}>Settings › Libraries</button> instead of uploading.</p>
    {/if}
  </div>
  {/if}
</div>

<Sheet open={!!fixing} onclose={() => (fixing = null)} title="What is this?">
  {#if fixing}
    <div class="fix">
      <p class="dim small file">{fixing.name}</p>
      <div class="seg">
        <button class:on={fKind === 'movie'} onclick={() => (fKind = 'movie')}>Movie</button>
        <button class:on={fKind === 'episode'} onclick={() => (fKind = 'episode')}>Episode</button>
      </div>
      <div class="fields">
        <input class="input" bind:value={fTitle} placeholder={fKind === 'movie' ? 'Title' : 'Show'} />
        <input class="input year" bind:value={fYear} placeholder="Year" inputmode="numeric" maxlength="4" />
      </div>
      {#if fKind === 'episode'}
        <div class="fields">
          <label class="mini"><span class="dim">Season</span><input class="input" bind:value={fSeason} inputmode="numeric" maxlength="2" /></label>
          <label class="mini"><span class="dim">Episode</span><input class="input" bind:value={fEpisode} inputmode="numeric" maxlength="3" /></label>
        </div>
      {/if}
      <button class="btn" disabled={fBusy || !fTitle} onclick={search}><Icon name="search" size={18} />Search</button>
      {#if fResults.length}
        <div class="results">
          {#each fResults as c}
            <button class="cand" class:on={fPick === c} onclick={() => (fPick = c)}>
              {#if c.image}<img src={c.image} alt="" loading="lazy" />{:else}<span class="ph"><Icon name="film" size={20} /></span>{/if}
              <span class="ct"><b>{c.name}</b>{#if c.year} <span class="dim">({c.year})</span>{/if}{#if c.overview}<span class="dim ov">{c.overview}</span>{/if}</span>
            </button>
          {/each}
        </div>
      {:else if fSearched}
        <p class="dim small">No matches online. It can still be filed under the name above.</p>
      {/if}
      {#if fixing.duplicate}
        <p class="small">{fixing.message}</p>
        <div class="btns">
          <button class="btn primary" disabled={fBusy} onclick={() => file('keep')}>Keep both versions</button>
          <button class="btn" disabled={fBusy} onclick={() => file('replace')}>Replace it</button>
        </div>
      {:else}
        <button class="btn primary" disabled={fBusy || !fTitle} onclick={() => file()}>{fPick ? `File as ${fPick.name}` : 'File it'}</button>
      {/if}
      <button class="btn ghost" onclick={() => discard(fixing!)}><Icon name="trash" size={18} />Remove from the Inbox</button>
    </div>
  {/if}
</Sheet>

<style>
  .wrap {
    padding: 0 var(--gutter) 40px;
    max-width: 860px;
  }
  .drop {
    position: relative;
    overflow: hidden;
    display: flex;
    flex-direction: column;
    align-items: center;
    text-align: center;
    gap: 10px;
    padding: 34px 22px 22px;
    border-style: dashed;
    transition: border-color 0.25s, background-color 0.25s, transform 0.25s var(--ease);
  }
  .drop.over {
    border-color: var(--accent);
    background: color-mix(in srgb, var(--accent) 10%, var(--panel));
    transform: scale(1.01);
  }
  .cone {
    position: absolute;
    inset: -60% 15% auto;
    height: 90%;
    background: radial-gradient(ellipse at 50% 0%, rgba(var(--accent-rgb), 0.16), transparent 70%);
    pointer-events: none;
    transition: opacity 0.3s;
  }
  .drop.over .cone {
    opacity: 1.6;
  }
  .drop h2 {
    margin: 4px 0 0;
    font-size: 20px;
  }
  .drop p {
    margin: 0;
    max-width: 480px;
    line-height: 1.45;
    font-size: 14.5px;
  }
  .free {
    font-size: 12.5px !important;
  }
  .btns {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
    justify-content: center;
    margin-top: 6px;
  }
  h3 {
    margin: 24px 4px 10px;
    font-size: 13px;
    font-weight: 600;
    text-transform: uppercase;
    letter-spacing: 0.08em;
  }
  .group {
    overflow: hidden;
  }
  .group > :global(* + *) {
    border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent);
  }
  .group.padded {
    padding: 16px;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .group.padded > :global(* + *) {
    border-top: 0;
  }
  .group.padded p {
    margin: 0;
    line-height: 1.45;
    font-size: 14.5px;
  }
  .row {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 62px;
    padding: 8px 12px 8px 14px;
    width: 100%;
    text-align: left;
  }
  .tap:active {
    background: var(--panel-hi);
  }
  .ico {
    width: 32px;
    height: 32px;
    border-radius: 8px;
    display: grid;
    place-items: center;
    background: var(--panel-hi);
    color: var(--accent-text);
    flex: none;
  }
  .ico.warn {
    color: var(--warn, #e8a33d);
  }
  .ico.good {
    color: var(--good, #3fbf8a);
  }
  .spin :global(svg) {
    animation: spin 1.4s linear infinite;
  }
  @keyframes spin {
    to { transform: rotate(360deg); }
  }
  .text {
    display: flex;
    flex-direction: column;
    gap: 3px;
    flex: 1;
    min-width: 0;
  }
  .name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    font-weight: 500;
  }
  .small {
    font-size: 13px;
  }
  .bar {
    display: block;
    height: 4px;
    border-radius: 2px;
    background: var(--panel-hi);
    overflow: hidden;
    margin-top: 3px;
  }
  .bar i {
    display: block;
    height: 100%;
    background: var(--accent);
    box-shadow: 0 0 10px rgba(var(--accent-rgb), 0.6);
    transition: width 0.4s var(--ease);
  }
  .btn.small {
    min-height: 34px;
    padding: 0 12px;
    font-size: 14px;
  }
  .linkrow {
    width: 100%;
    min-height: 44px;
    font-size: 14px;
  }
  .inline {
    color: var(--accent-text);
    font-weight: 600;
  }
  .fix {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 0 2px 4px;
  }
  .file {
    margin: 0;
    word-break: break-all;
  }
  .seg {
    display: flex;
    background: var(--panel-hi);
    border-radius: var(--radius);
    padding: 3px;
  }
  .seg button {
    flex: 1;
    min-height: 38px;
    border-radius: calc(var(--radius) - 2px);
    font-weight: 600;
    transition: background-color 0.2s;
  }
  .seg button.on {
    background: var(--accent);
    color: var(--bright);
  }
  .fields {
    display: flex;
    gap: 10px;
  }
  .year {
    width: 96px;
    flex: none;
  }
  .mini {
    display: grid;
    gap: 4px;
    flex: 1;
    font-size: 13px;
  }
  .results {
    display: flex;
    flex-direction: column;
    gap: 6px;
    max-height: 300px;
    overflow: auto;
  }
  .cand {
    display: flex;
    gap: 12px;
    padding: 8px;
    border-radius: var(--radius);
    border: 1px solid transparent;
    text-align: left;
    align-items: flex-start;
  }
  .cand.on {
    border-color: var(--accent);
    background: rgba(var(--accent-rgb), 0.1);
  }
  .cand img,
  .ph {
    width: 46px;
    height: 69px;
    object-fit: cover;
    border-radius: 6px;
    flex: none;
    background: var(--panel-hi);
    display: grid;
    place-items: center;
  }
  .ct {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 14px;
    min-width: 0;
  }
  .ov {
    font-size: 12.5px;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
</style>
