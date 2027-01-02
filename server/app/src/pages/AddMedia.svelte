<script lang="ts">
  // Add media: say what the files are and which drive they go to, then drop them (or a whole season
  // folder). They're written straight onto that drive; the server works out what each one is, names it
  // the way Jellyfin likes and files it into the library. Files it isn't sure about wait here for a quick confirm.
  import { appear, fold } from '../lib/motion';
  import { locale } from '../lib/i18n.svelte';
  import { onDestroy } from 'svelte';
  import { get, post, del } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { uploads, fmtBytes, type Upload, type UploadHome, type UploadKind, type LibraryType, type UploadTarget } from '../lib/uploads.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';

  type Guess = { kind: 'movie' | 'episode'; title: string; year?: number | null; season?: number | null; episode?: number | null; quality?: string | null };
  type Candidate = { name: string; year?: number | null; overview?: string | null; image?: string | null; tmdbId?: string | null; tvdbId?: string | null; imdbId?: string | null };
  type Entry = { id: string; name: string; size: number; added: string; status: 'waiting' | 'review' | 'filed' | 'failed'; guess?: Guess | null; candidates?: Candidate[] | null; message?: string | null; target?: string | null; duplicate: boolean; wantKind?: string | null; library?: string | null };
  type Dest = { type: LibraryType; library: string; path: string; free?: number | null; total?: number | null; network: boolean; writable: boolean };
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

  // ---- where uploads go
  let dests = $state<Dest[] | null>(null);
  /** The one place uploads go, when an admin set one; then there is nothing to pick here. */
  let home = $state<UploadHome | null>(null);
  let best = $state<Partial<Record<LibraryType, string | null>>>({});
  const DEST_KEY = 'lc-upload-dest';
  const saved = ((): UploadTarget => {
    try {
      return { kind: 'auto', ...JSON.parse(localStorage.getItem(DEST_KEY) ?? '{}') };
    } catch {
      return { kind: 'auto' };
    }
  })();
  let kind = $state<UploadKind>(['movie', 'episode'].includes(saved.kind) ? saved.kind : 'auto');
  let chosen = $state<Partial<Record<LibraryType, string | null>>>({ movies: saved.movies, tvshows: saved.tvshows });

  async function loadDests() {
    try {
      const r = await get<{ destinations: Dest[]; best: Partial<Record<LibraryType, string | null>>; home?: UploadHome | null }>('/api/media/destinations');
      dests = r.destinations;
      best = r.best;
      home = r.home ?? null;
    } catch {
      /* the next tick tries again */
    }
  }
  loadDests();

  const ofType = (t: LibraryType) => dests?.filter((d) => d.type === t) ?? [];
  /** The folder a type goes to: the saved pick if it still exists, else the server's choice (most room). */
  const pathFor = (t: LibraryType) => {
    const list = ofType(t);
    const c = chosen[t];
    return [c, best[t]].find((p) => p && list.some((d) => d.path === p && d.writable)) ?? list.find((d) => d.writable)?.path ?? null;
  };
  const typesFor = (k: UploadKind): LibraryType[] =>
    k === 'movie' ? ['movies'] : k === 'episode' ? ['tvshows'] : ['movies', 'tvshows'];
  const kinds = $derived<{ k: UploadKind; label: string }[]>([
    { k: 'auto', label: 'Auto-detect' },
    { k: 'movie', label: 'Movie' },
    { k: 'episode', label: 'TV show' },
  ]);
  const typeLabel: Record<LibraryType, string> = { movies: 'Movies', tvshows: 'TV shows' };
  const missing = $derived(dests && !home ? typesFor(kind).filter((t) => !ofType(t).length) : []);
  const ready = $derived(!!dests && (home ? typesFor(kind).some((t) => (t === 'movies' ? home!.canMovies : home!.canShows)) : typesFor(kind).some((t) => pathFor(t))));

  function target(): UploadTarget {
    if (home) return { kind };
    return { kind, movies: pathFor('movies'), tvshows: pathFor('tvshows') };
  }
  function save() {
    try {
      localStorage.setItem(DEST_KEY, JSON.stringify({ kind, ...chosen }));
    } catch {
      /* private mode */
    }
  }
  function setKind(k: UploadKind) {
    kind = k;
    save();
  }
  function choose(t: LibraryType, path: string) {
    chosen = { ...chosen, [t]: path };
    save();
  }
  const shortPath = (p: string) => {
    const parts = p.split('/').filter(Boolean);
    return parts.length > 3 ? `…/${parts.slice(-3).join('/')}` : p;
  };
  const used = (d: Dest) => (d.total && d.free != null ? Math.min(100, Math.max(0, Math.round((1 - d.free / d.total) * 100))) : 0);
  const destOf = (path?: string | null) => dests?.find((d) => d.path === path);
  const where = (u: Upload) => {
    const d = destOf(u.library ?? (home || u.target.kind === 'auto' ? null : pathFor(typesFor(u.target.kind)[0])));
    return d ? ` → ${d.library} · ${shortPath(d.path)}` : '';
  };

  if (app.isAdmin) get<{ enabled: boolean; active: boolean; share: string }>('/api/admin/samba').then((s) => (samba = s)).catch(() => {});
  let ticks = 0;
  const timer = setInterval(() => {
    load();
    if (++ticks % 5 === 0) loadDests();   // free space moves as files arrive
  }, 4000);
  onDestroy(() => clearInterval(timer));

  const review = $derived(inbox?.entries.filter((e) => e.status === 'review' || e.status === 'failed') ?? []);
  const sorting = $derived(inbox?.entries.filter((e) => e.status === 'waiting') ?? []);
  const filed = $derived(inbox?.entries.filter((e) => e.status === 'filed' && e.message !== 'Ignored').slice(0, 30) ?? []);

  function pick(files: FileList | null) {
    if (!files?.length) return;
    if (!ready) {
      app.notify(home?.text ? home.text : missing.length ? `Add a ${typeLabel[missing[0]]} library first.` : 'Lightcone can’t write to any of these folders yet. Settings, Storage shows why.', 'error');
      return;
    }
    uploads.add(files, target());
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
  let fLibrary = $state<string | null>(null);
  const fType = $derived<LibraryType>(fKind === 'episode' ? 'tvshows' : 'movies');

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
    fLibrary = e.library ?? null;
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
        library: home ? null : fLibrary && ofType(fType).some((d) => d.path === fLibrary) ? fLibrary : pathFor(fType),
      });
      if (r.status === 'filed') {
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
  <div class="dest panel">
    <div class="dest-head">
      <span class="dim small">What is it?</span>
      <div class="seg" role="radiogroup" aria-label="What is it?">
        {#each kinds as o (o.k)}
          <button transition:fold role="radio" aria-checked={kind === o.k} class:on={kind === o.k} onclick={() => setKind(o.k)}>{o.label}</button>
        {/each}
      </div>
    </div>
    {#if !dests}
      <p in:appear class="dim small">Looking at your library folders…</p>
    {:else if home}
      <div in:appear class="home">
        <span class="ico" class:warn={home.state !== 'ok'}><Icon name={home.state !== 'ok' ? 'info' : home.network ? 'wifi' : 'disk'} size={18} /></span>
        <span class="text">
          {#if home.state === 'ok'}
            <span class="name">Goes to <span translate="no">{home.folder}</span></span>
            <span class="dim small">{home.free != null ? `${fmtBytes(home.free)} free · ` : ''}{kind === 'auto' ? 'sorted into movies and shows' : kind === 'movie' ? 'filed under movies' : 'filed under shows'}</span>
          {:else}
            <span class="name">Uploads can’t go in right now</span>
            <span class="small warn-text">{home.text}</span>
          {/if}
        </span>
        {#if app.isAdmin}<button class="btn ghost small" onclick={() => app.navigate('/settings/storage')}>Change</button>{/if}
      </div>
    {:else}
      {#each typesFor(kind) as t (t)}
        <div transition:fold class="drives">
          <span class="dim small">{kind === 'auto' ? `${typeLabel[t]} go to` : 'Goes to'}</span>
          {#if !ofType(t).length}
            <p in:appear class="small none">No {typeLabel[t]} library yet.{#if app.isAdmin} <button transition:fold class="inline" onclick={() => app.navigate('/settings/libraries')}>Add one in Settings › Libraries</button>{/if}</p>
          {:else}
            <div in:appear class="drive-list">
              {#each ofType(t) as d (d.path)}
                <button transition:fold class="drive" class:on={pathFor(t) === d.path} disabled={!d.writable} onclick={() => choose(t, d.path)} title={d.path}>
                  <span class="ico"><Icon name={d.network ? 'wifi' : 'disk'} size={18} /></span>
                  <span class="text">
                    <span class="name">{#if new Set(ofType(t).map((x) => x.library)).size > 1}{d.library} <span in:appear class="dim">· {d.network ? 'Network' : 'Local disk'}</span>{:else}{d.network ? 'Network share' : 'Local disk'}{/if}</span>
                    <span class="dim small path">{shortPath(d.path)}</span>
                    {#if d.writable}
                      <span in:appear class="bar meter" class:low={d.free != null && d.free < 50e9}><i style="width: {used(d)}%"></i></span>
                      <span in:appear class="dim small">{d.free != null ? `${fmtBytes(d.free)} free` : 'Free space unknown'}{d.total ? ` of ${fmtBytes(d.total)}` : ''}</span>
                    {:else}
                      <span in:appear class="small warn-text">Read-only for Lightcone</span>
                    {/if}
                  </span>
                  {#if pathFor(t) === d.path}<span transition:fold class="tick"><Icon name="check" size={16} /></span>{/if}
                </button>
              {/each}
            </div>
            {#if ofType(t).some((d) => !d.writable)}
              <p in:appear class="small none">Lightcone may only read {ofType(t).filter((d) => !d.writable).map((d) => shortPath(d.path)).join(' and ')}, so nothing can be uploaded there.{' '}{#if app.isAdmin}<button class="inline" onclick={() => app.navigate('/settings/storage')}>See why and fix it</button>{:else}An admin can change that.{/if}</p>
            {/if}
          {/if}
        </div>
      {/each}
    {/if}
  </div>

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
    <h2>{kind === 'movie' ? 'Drop movies here' : kind === 'episode' ? 'Drop episodes or a season folder here' : 'Drop movies and episodes here'}</h2>
    <p class="dim">Lightcone recognises each file, names it properly and files it in {home ? 'the right folder' : 'the folder picked above'}. Files go straight to that drive, and an upload picks up where it stopped.</p>
    <div class="btns">
      <button class="btn primary" onclick={() => fileInput.click()}><Icon name="plus" size={18} />Choose files</button>
      <button class="btn" onclick={() => folderInput.click()}><Icon name="folder" size={18} />Choose a folder</button>
    </div>
    <input bind:this={fileInput} type="file" multiple accept="video/*,.mkv,.avi,.m2ts,.ts,.srt,.ass,.vtt,.sub,.idx" hidden onchange={(e) => { pick((e.target as HTMLInputElement).files); (e.target as HTMLInputElement).value = ''; }} />
    <input bind:this={folderInput} type="file" webkitdirectory hidden onchange={(e) => { pick((e.target as HTMLInputElement).files); (e.target as HTMLInputElement).value = ''; }} />
  </div>

  {#if uploads.list.length}
    <h3 transition:fold class="label dim">Uploading</h3>
    <div transition:fold class="group panel">
      {#each uploads.list as u (u.key)}
        <div transition:fold class="row">
          <span class="ico"><Icon name={u.state === 'done' ? 'check' : u.state === 'failed' ? 'x' : 'upload'} size={18} /></span>
          <span class="text">
            <span class="name" translate="no">{u.name}</span>
            <span class="dim small">
              {#if u.state === 'uploading'}{fmtBytes(u.sent)} of {fmtBytes(u.size)} · {eta(u)}{where(u)}
              {:else if u.state === 'queued'}Waiting · {fmtBytes(u.size)}{where(u)}
              {:else if u.state === 'done'}Uploaded, sorting it now
              {:else}{u.error}{/if}
            </span>
            {#if u.state === 'uploading' || u.state === 'queued'}
              <span transition:fold class="bar"><i style="width: {pct(u)}%"></i></span>
            {/if}
          </span>
          {#if u.state === 'failed'}
            <button in:appear class="btn small" onclick={() => uploads.retry(u, target())}>Retry</button>
          {:else if u.state !== 'done'}
            <button in:appear class="btn ghost small" onclick={() => uploads.cancel(u)} aria-label="Cancel">Cancel</button>
          {/if}
        </div>
      {/each}
      {#if uploads.list.some((u) => u.state === 'done')}
        <button transition:fold class="linkrow dim" onclick={() => uploads.clearDone()}>Clear finished</button>
      {/if}
    </div>
  {/if}

  {#if review.length}
    <h3 transition:fold class="label dim">Needs a look</h3>
    <div transition:fold class="group panel">
      {#each review as e (e.id)}
        <button transition:fold class="row tap" onclick={() => openFix(e)}>
          <span class="ico warn"><Icon name="wand" size={18} /></span>
          <span class="text">
            <span class="name" translate="no">{e.name}</span>
            <span class="dim small">{e.message ?? (e.guess ? `Is this ${e.guess.title}${e.guess.year ? ` (${e.guess.year})` : ''}?` : 'Not sure what this is.')}</span>
          </span>
          <Icon name="forward" size={16} />
        </button>
      {/each}
    </div>
  {/if}

  {#if sorting.length}
    <h3 transition:fold class="label dim">Sorting</h3>
    <div transition:fold class="group panel">
      {#each sorting as e (e.id)}
        <div transition:fold class="row">
          <span class="ico spin"><Icon name="refresh" size={18} /></span>
          <span class="text"><span class="name" translate="no">{e.name}</span><span class="dim small">{fmtBytes(e.size)} · {e.message ?? 'finding out what it is'}</span></span>
        </div>
      {/each}
    </div>
  {/if}

  {#if filed.length}
    <h3 transition:fold class="label dim">Recently added</h3>
    <div transition:fold class="group panel">
      {#each filed as e (e.id)}
        <div transition:fold class="row">
          <span class="ico good"><Icon name="check" size={18} /></span>
          <span class="text"><span class="name" translate="no">{e.target ?? e.name}</span><span class="dim small">{new Date(e.added).toLocaleString(locale())}</span></span>
        </div>
      {/each}
    </div>
  {/if}

  {#if samba?.enabled || app.isAdmin}
  <h3 transition:fold class="label dim">Other ways in</h3>
  <div transition:fold class="group panel padded">
    {#if samba?.enabled}
      <p in:appear><b>From a computer on your network:</b> open the <b>{samba.share}</b> share on this server and copy files in. They’re sorted the same way.</p>
    {:else if app.isAdmin}
      <p in:appear class="dim">Prefer copying over the network? Turn on the Inbox share in <button class="inline" onclick={() => app.navigate('/settings/storage')}>Settings › Storage</button>.</p>
    {/if}
    {#if app.isAdmin}
      <p transition:fold class="dim">Already have a media folder or a NAS? Add it as a library folder in <button class="inline" onclick={() => app.navigate('/settings/libraries')}>Settings › Libraries</button> instead of uploading.</p>
    {/if}
  </div>
  {/if}
</div>

<Sheet open={!!fixing} onclose={() => (fixing = null)} title="What is this?">
  {#if fixing}
    <div transition:fold class="fix">
      <p class="dim small file" translate="no">{fixing.name}</p>
      <div class="seg">
        <button class:on={fKind === 'movie'} onclick={() => (fKind = 'movie')}>Movie</button>
        <button class:on={fKind === 'episode'} onclick={() => (fKind = 'episode')}>Episode</button>
      </div>
      <div class="fields">
        <input class="input" bind:value={fTitle} placeholder={fKind === 'movie' ? 'Title' : 'Show'} />
        <input class="input year" bind:value={fYear} placeholder="Year" inputmode="numeric" maxlength="4" />
      </div>
      {#if fKind === 'episode'}
        <div transition:fold class="fields">
          <label class="mini"><span class="dim">Season</span><input class="input" bind:value={fSeason} inputmode="numeric" maxlength="2" /></label>
          <label class="mini"><span class="dim">Episode</span><input class="input" bind:value={fEpisode} inputmode="numeric" maxlength="3" /></label>
        </div>
      {/if}
      {#if !home && ofType(fType).length > 1}
        <label transition:fold class="mini"><span class="dim">Goes to</span>
          <select class="input" value={fLibrary && ofType(fType).some((d) => d.path === fLibrary) ? fLibrary : pathFor(fType)} onchange={(e) => (fLibrary = (e.target as HTMLSelectElement).value)}>
            {#each ofType(fType) as d (d.path)}
              <option value={d.path} disabled={!d.writable}>{d.library} · {shortPath(d.path)}{d.free != null ? ` · ${fmtBytes(d.free)} free` : ''}</option>
            {/each}
          </select>
        </label>
      {/if}
      <button class="btn" disabled={fBusy || !fTitle} onclick={search}><Icon name="search" size={18} />Search</button>
      {#if fResults.length}
        <div in:appear class="results">
          {#each fResults as c}
            <button transition:fold class="cand" class:on={fPick === c} onclick={() => (fPick = c)}>
              {#if c.image}<img in:appear src={c.image} alt="" loading="lazy" />{:else}<span in:appear class="ph"><Icon name="film" size={20} /></span>{/if}
              <span class="ct"><b translate="no">{c.name}</b>{#if c.year} <span transition:fold class="dim">({c.year})</span>{/if}{#if c.overview}<span transition:fold class="dim ov" translate="no">{c.overview}</span>{/if}</span>
            </button>
          {/each}
        </div>
      {:else if fSearched}
        <p in:appear class="dim small">No matches online. It can still be filed under the name above.</p>
      {/if}
      {#if fixing.duplicate}
        <p in:appear class="small">{fixing.message}</p>
        <div in:appear class="btns">
          <button class="btn primary" disabled={fBusy} onclick={() => file('keep')}>Keep both versions</button>
          <button class="btn" disabled={fBusy} onclick={() => file('replace')}>Replace it</button>
        </div>
      {:else}
        <button in:appear class="btn primary" disabled={fBusy || !fTitle} onclick={() => file()}>{fPick ? `File as ${fPick.name}` : 'File it'}</button>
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
  .dest {
    display: flex;
    flex-direction: column;
    gap: 14px;
    padding: 16px;
    margin-bottom: 14px;
  }
  .dest-head,
  .drives {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .dest .seg {
    flex-wrap: wrap;
  }
  .dest .seg button {
    min-width: 96px;
  }
  .home {
    display: flex;
    align-items: center;
    gap: 12px;
  }
  .home .name {
    white-space: normal;
    overflow-wrap: anywhere;
  }
  .drive-list {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
    gap: 8px;
  }
  .drive {
    position: relative;
    display: flex;
    align-items: flex-start;
    gap: 12px;
    padding: 12px;
    border-radius: var(--radius);
    border: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
    background: var(--panel);
    text-align: left;
    transition: border-color 0.2s, background-color 0.2s, transform 0.2s var(--ease);
  }
  .drive:not(:disabled):hover {
    border-color: color-mix(in srgb, var(--accent) 55%, var(--line));
  }
  .drive:not(:disabled):active {
    transform: scale(0.985);
  }
  .drive.on {
    border-color: var(--accent);
    background: color-mix(in srgb, var(--accent) 9%, var(--panel));
    box-shadow: 0 0 0 1px var(--accent), 0 0 22px rgba(var(--accent-rgb), 0.14);
  }
  .drive:disabled {
    opacity: 0.55;
    cursor: not-allowed;
  }
  .drive .name {
    padding-right: 20px;
  }
  .drive .path {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    font-family: var(--mono, ui-monospace, monospace);
    font-size: 12px;
  }
  .meter {
    margin: 4px 0 1px;
  }
  .meter.low i {
    background: var(--warn, #e8a33d);
    box-shadow: none;
  }
  .tick {
    position: absolute;
    top: 10px;
    right: 10px;
    color: var(--accent-text);
  }
  .none {
    margin: 0;
  }
  .warn-text {
    color: var(--warn, #e8a33d);
  }
  select.input {
    width: 100%;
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
    color: var(--on-accent);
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
