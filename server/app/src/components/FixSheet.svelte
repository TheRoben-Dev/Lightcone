<script lang="ts">
  // Library care for one title on this server (owner and admins): fix a wrong match, edit the
  // details, pick artwork, refresh, split or delete. Edited fields are locked so a refresh keeps them.
  import { sideways } from '../lib/sideways';
  import { appear, fold } from '../lib/motion';
  import { get, post, put, del, type Item } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { checkup } from '../lib/checkup.svelte';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';
  import MoveSheet from './MoveSheet.svelte';
  import ShrinkSheet from './ShrinkSheet.svelte';

  let { item, open, onclose }: { item: Item; open: boolean; onclose: () => void } = $props();

  type Dto = Record<string, any>;
  let jfId = $state<string | null>(null);
  let dto = $state<Dto | null>(null);
  let error = $state('');
  let tab = $state<'match' | 'details' | 'art' | 'more'>('match');
  let busy = $state(false);

  $effect(() => {
    if (!open || jfId) return;
    get<{ id: string }>(`/api/admin/resolve?id=${encodeURIComponent(item.id)}`)
      .then(async (r) => {
        jfId = r.id;
        dto = await get<Dto>(`/api/admin/item/${r.id}`);
        resetForm();
        qName = dto.Name ?? item.title;
        qYear = dto.ProductionYear ? String(dto.ProductionYear) : '';
      })
      .catch(() => (error = 'This title isn’t on this server (it’s from another server you added), so it can’t be edited here.'));
  });

  const kind = $derived(dto?.Type === 'Series' ? 'Series' : 'Movie');
  const fileCount = $derived(dto?.MediaSources?.length ?? 0);

  // ---- details
  let f = $state({ Name: '', SortName: '', OriginalTitle: '', ProductionYear: '', OfficialRating: '', Overview: '', Genres: '', Tags: '' });
  function resetForm() {
    if (!dto) return;
    f = {
      Name: dto.Name ?? '',
      SortName: dto.SortName ?? '',
      OriginalTitle: dto.OriginalTitle ?? '',
      ProductionYear: dto.ProductionYear ? String(dto.ProductionYear) : '',
      OfficialRating: dto.OfficialRating ?? '',
      Overview: dto.Overview ?? '',
      Genres: (dto.Genres ?? []).join(', '),
      Tags: (dto.Tags ?? []).join(', '),
    };
  }
  async function saveDetails() {
    if (!jfId) return;
    busy = true;
    const list = (s: string) => s.split(',').map((x) => x.trim()).filter(Boolean);
    try {
      await put(`/api/admin/item/${jfId}`, {
        Name: f.Name,
        SortName: f.SortName,
        OriginalTitle: f.OriginalTitle,
        ProductionYear: f.ProductionYear ? Number(f.ProductionYear) : null,
        OfficialRating: f.OfficialRating || null,
        Overview: f.Overview,
        Genres: list(f.Genres),
        Tags: list(f.Tags),
      });
      app.notify('Saved. Everyone sees it in a moment.', 'good');
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  // ---- match
  let qName = $state('');
  let qYear = $state('');
  let results = $state<Dto[] | null>(null);
  async function search() {
    if (!jfId) return;
    busy = true;
    try {
      results = await post<Dto[]>(`/api/admin/item/${jfId}/search`, { name: qName, year: qYear ? Number(qYear) : null, kind });
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function match(r: Dto) {
    if (!jfId) return;
    busy = true;
    try {
      await post(`/api/admin/item/${jfId}/match`, r);
      app.notify(`Matched to ${r.Name}. Details and artwork update in a moment.`, 'good');
      setTimeout(() => app.dirty++, 6000);
      onclose();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  // ---- artwork
  let artType = $state<'Primary' | 'Backdrop' | 'Logo'>('Primary');
  let art = $state<{ Url: string; Width?: number; Height?: number; ProviderName?: string; Language?: string }[] | null>(null);
  let artFile: HTMLInputElement;
  async function loadArt() {
    if (!jfId) return;
    art = null;
    try {
      const r = await get<{ Images: typeof art }>(`/api/admin/item/${jfId}/images?type=${artType}`);
      art = r.Images ?? [];
    } catch (e) {
      art = [];
      app.notify((e as Error).message, 'error');
    }
  }
  $effect(() => {
    if (tab === 'art' && jfId) {
      void artType;
      loadArt();
    }
  });
  async function useArt(url: string) {
    busy = true;
    try {
      await post(`/api/admin/item/${jfId}/image`, { type: artType, url });
      app.notify('Artwork changed.', 'good');
      setTimeout(() => app.dirty++, 2000);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function uploadArt(file: File | undefined) {
    if (!file || !jfId) return;
    busy = true;
    try {
      const res = await fetch(`/api/admin/item/${jfId}/image/upload?type=${artType}`, { method: 'POST', credentials: 'same-origin', headers: { 'content-type': file.type }, body: file });
      if (!res.ok) throw new Error((await res.json().catch(() => ({}))).error ?? `The server said ${res.status}.`);
      app.notify('Artwork uploaded.', 'good');
      setTimeout(() => app.dirty++, 2000);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  // ---- more
  async function refresh(replace: boolean) {
    await post(`/api/admin/item/${jfId}/refresh${replace ? '?replace=true' : ''}`);
    app.notify(replace ? 'Fetching everything again (locked fields stay).' : 'Looking for missing details and artwork.', 'good');
  }
  async function split() {
    if (!confirm('Show each file of this title as its own entry?')) return;
    await post(`/api/admin/item/${jfId}/split`);
    app.notify('Split. The library updates in a moment.', 'good');
  }
  let asked = $state(false);
  async function checkFiles() {
    asked = true;
    try {
      await checkup.ask(jfId!, { full: true });
      app.notify('It runs while nobody is watching. Follow it in Settings, under Library check-up.', 'good');
    } catch (e) {
      asked = false;
      app.notify((e as Error).message, 'error');
    }
  }
  let shrinking = $state(false);
  let moving = $state(false);
  let delPw = $state('');
  let delError = $state('');   // shown in the box itself: a toast covers it on a phone
  let deleting = $state(false);
  async function remove() {
    if (!confirm(`Delete “${item.title}” and its files from the server's disk? This can't be undone.`)) return;
    delError = '';
    deleting = true;
    try {
      await del(`/api/admin/item/${jfId}?password=${encodeURIComponent(delPw)}`);
      app.dirty++;
      app.notify('Deleted.', 'good');
      onclose();
      app.back();
    } catch (e) {
      delError = (e as Error).message;
    } finally {
      deleting = false;
    }
  }
</script>

<Sheet {open} {onclose} wide title="Edit {item.title}">
  <div class="fx">
    {#if error}
      <p in:appear class="dim">{error}</p>
    {:else if !dto}
      <p in:appear class="dim">Loading…</p>
    {:else}
      <div in:appear class="tabs" use:sideways>
        <button class:on={tab === 'match'} onclick={() => (tab = 'match')}><Icon name="wand" size={16} />Fix match</button>
        <button class:on={tab === 'details'} onclick={() => (tab = 'details')}><Icon name="edit" size={16} />Details</button>
        <button class:on={tab === 'art'} onclick={() => (tab = 'art')}><Icon name="image" size={16} />Artwork</button>
        <button class:on={tab === 'more'} onclick={() => (tab = 'more')}><Icon name="more" size={16} />More</button>
      </div>

      {#if tab === 'match'}
        <p in:appear class="dim small">Wrong film or show? Search for the right one; its details, cast and artwork replace these.</p>
        <form in:appear class="line" onsubmit={(e) => { e.preventDefault(); search(); }}>
          <input class="input" bind:value={qName} placeholder="Title" />
          <input class="input year" bind:value={qYear} placeholder="Year" inputmode="numeric" maxlength="4" />
          <button class="btn" disabled={busy || !qName}><Icon name="search" size={18} /></button>
        </form>
        {#if results}
          <div transition:fold class="results">
            {#each results as r}
              <button transition:fold class="cand" onclick={() => match(r)} disabled={busy}>
                {#if r.ImageUrl}<img in:appear src={r.ImageUrl} alt="" loading="lazy" />{:else}<span in:appear class="ph"><Icon name="film" size={20} /></span>{/if}
                <span class="ct">
                  <b>{r.Name}</b>{#if r.ProductionYear} <span transition:fold class="dim">({r.ProductionYear})</span>{/if}
                  {#if r.Overview}<span transition:fold class="dim ov">{r.Overview}</span>{/if}
                  <span class="dim tiny">{r.SearchProviderName}</span>
                </span>
              </button>
            {:else}
              <p in:appear class="dim small">Nothing found. Try the original title, or without the year.</p>
            {/each}
          </div>
        {/if}
      {:else if tab === 'details'}
        <div in:appear class="form">
          <label class="field"><span class="dim">Title</span><input class="input" bind:value={f.Name} /></label>
          <div class="two">
            <label class="field"><span class="dim">Sort as</span><input class="input" bind:value={f.SortName} /></label>
            <label class="field"><span class="dim">Original title</span><input class="input" bind:value={f.OriginalTitle} /></label>
          </div>
          <div class="two">
            <label class="field"><span class="dim">Year</span><input class="input" bind:value={f.ProductionYear} inputmode="numeric" maxlength="4" /></label>
            <label class="field"><span class="dim">Age rating</span><input class="input" bind:value={f.OfficialRating} placeholder="PG-13, 15, …" /></label>
          </div>
          <label class="field"><span class="dim">Summary</span><textarea class="input area" bind:value={f.Overview} rows="5"></textarea></label>
          <label class="field"><span class="dim">Genres (comma separated)</span><input class="input" bind:value={f.Genres} /></label>
          <label class="field"><span class="dim">Tags</span><input class="input" bind:value={f.Tags} /></label>
          <div class="btns">
            <button class="btn primary" disabled={busy} onclick={saveDetails}>Save</button>
            <button class="btn ghost" onclick={resetForm}>Undo changes</button>
          </div>
          {#if dto.LockedFields?.length}<p transition:fold class="dim tiny">Kept on refresh: {dto.LockedFields.join(', ')}</p>{/if}
        </div>
      {:else if tab === 'art'}
        <div in:appear class="tabs small" use:sideways>
          {#each ['Primary', 'Backdrop', 'Logo'] as t}
            <button transition:fold class:on={artType === t} onclick={() => (artType = t as typeof artType)}>{t === 'Primary' ? 'Poster' : t}</button>
          {/each}
        </div>
        <div in:appear class="art" class:wide={artType !== 'Primary'}>
          {#if art === null}
            <p in:appear class="dim small">Looking for artwork…</p>
          {:else}
            {#each art.slice(0, 40) as a (a.Url)}
              <button transition:fold class="pic" onclick={() => useArt(a.Url)} disabled={busy} title="{a.ProviderName ?? ''} {a.Width ?? ''}×{a.Height ?? ''} {a.Language ?? ''}">
                <img src={a.Url} alt="" loading="lazy" />
              </button>
            {:else}
              <p in:appear class="dim small">No artwork found online.</p>
            {/each}
          {/if}
        </div>
        <button in:appear class="btn" onclick={() => artFile.click()} disabled={busy}><Icon name="upload" size={18} />Upload your own</button>
        <input in:appear bind:this={artFile} type="file" accept="image/jpeg,image/png,image/webp" hidden onchange={(e) => uploadArt((e.target as HTMLInputElement).files?.[0])} />
      {:else}
        <div in:appear class="list">
          <button class="row" onclick={() => refresh(false)}><Icon name="refresh" size={18} /><span><b>Refresh</b><span class="dim small">Fill in missing details and artwork</span></span></button>
          <button class="row" onclick={() => refresh(true)}><Icon name="replay" size={18} /><span><b>Replace all details</b><span class="dim small">Fetch everything again; your edits stay</span></span></button>
          {#if fileCount > 1}
            <button transition:fold class="row" onclick={split}><Icon name="collection" size={18} /><span><b>Split versions</b><span class="dim small">{fileCount} files are grouped as one title</span></span></button>
          {/if}
        </div>
        {#if dto.Type === 'Movie' || dto.Type === 'Series'}
          <button in:appear class="row" onclick={() => (shrinking = true)}><Icon name="shrink" size={18} /><span><b>Shrink</b><span class="dim small">A smaller copy replaces the files and frees up space</span></span></button>
          <button in:appear class="row" onclick={() => (moving = true)}><Icon name="move" size={18} /><span><b>Move to another folder</b><span class="dim small">To the NAS or another disk. Everything about it stays.</span></span></button>
        {/if}
        {#if dto.Type === 'Movie' || dto.Type === 'Series'}
          <button in:appear class="row" disabled={asked} onclick={checkFiles}><Icon name="checkup" size={18} /><span><b>Check the files</b><span class="dim small">Plays all of it in the background and looks for damage. Changes nothing.</span></span></button>
        {/if}
        {#if dto.Path}<p transition:fold class="dim tiny path">{dto.Path}</p>{/if}
        <div in:appear class="danger">
          <p class="small"><b>Delete from the server</b>: removes the files from disk.</p>
          <div class="line">
            <input class="input" type="password" bind:value={delPw} placeholder="Your password" autocomplete="current-password" />
            <button class="btn" disabled={!delPw || deleting} onclick={remove}><Icon name="trash" size={18} />{deleting ? 'Deleting…' : 'Delete'}</button>
          </div>
          {#if delError}<p transition:fold class="small err" role="alert">{delError}</p>{/if}
        </div>
      {/if}
    {/if}
  </div>
</Sheet>
{#if jfId}<MoveSheet ids={[jfId]} open={moving} onclose={() => (moving = false)} onstart={onclose} />{/if}
{#if jfId}<ShrinkSheet ids={[jfId]} open={shrinking} onclose={() => (shrinking = false)} onstart={onclose} />{/if}

<style>
  .fx {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 0 2px 4px;
    min-height: 200px;
  }
  .tabs {
    display: flex;
    gap: 4px;
    background: var(--panel-hi);
    border-radius: var(--radius);
    padding: 3px;
    overflow-x: auto;
    scrollbar-width: none;
  }
  .tabs button {
    flex: 1;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    min-height: 38px;
    padding: 0 10px;
    border-radius: calc(var(--radius) - 2px);
    font-weight: 600;
    font-size: 14px;
    white-space: nowrap;
    transition: background-color 0.2s;
  }
  .tabs button.on {
    background: var(--accent);
    color: var(--on-accent);
  }
  .tabs.small button {
    min-height: 32px;
  }
  .small {
    font-size: 13px;
    margin: 0;
  }
  .tiny {
    font-size: 11.5px;
    margin: 0;
  }
  .line {
    display: flex;
    gap: 8px;
  }
  .year {
    width: 90px;
    flex: none;
  }
  .results {
    display: flex;
    flex-direction: column;
    gap: 6px;
    max-height: 48vh;
    overflow: auto;
  }
  .cand {
    display: flex;
    gap: 12px;
    padding: 8px;
    border-radius: var(--radius);
    text-align: left;
    align-items: flex-start;
    border: 1px solid transparent;
  }
  .cand:hover,
  .cand:focus-visible {
    border-color: var(--accent);
    background: rgba(var(--accent-rgb), 0.08);
  }
  .cand img,
  .ph {
    width: 50px;
    height: 75px;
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
    -webkit-line-clamp: 3;
    line-clamp: 3;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
  .form {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .field {
    display: grid;
    gap: 5px;
    font-size: 13px;
    min-width: 0;
  }
  .two {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 10px;
  }
  .area {
    min-height: 110px;
    padding: 10px 14px;
    resize: vertical;
    line-height: 1.4;
    font-size: 15px;
  }
  .btns {
    display: flex;
    gap: 10px;
  }
  .art {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(92px, 1fr));
    gap: 8px;
    max-height: 46vh;
    overflow: auto;
  }
  .art.wide {
    grid-template-columns: repeat(auto-fill, minmax(170px, 1fr));
  }
  .pic {
    border-radius: 8px;
    overflow: hidden;
    background: var(--panel-hi);
    transition: transform 0.2s var(--ease), box-shadow 0.2s;
  }
  .pic:hover {
    transform: scale(1.03);
    box-shadow: 0 0 0 2px var(--accent);
  }
  .pic img {
    display: block;
    width: 100%;
    aspect-ratio: 2/3;
    object-fit: cover;
  }
  .art.wide .pic img {
    aspect-ratio: 16/9;
    object-fit: contain;
  }
  .list {
    display: flex;
    flex-direction: column;
  }
  .row {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 56px;
    text-align: left;
  }
  .row span {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .row :global(svg) {
    color: var(--accent-text);
    flex: none;
  }
  .path {
    word-break: break-all;
  }
  .err { margin: 0; color: var(--bad); overflow-wrap: anywhere; }
  .danger {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px;
    border-radius: var(--radius);
    border: 1px solid color-mix(in srgb, var(--bad) 45%, transparent);
  }
  @media (max-width: 520px) {
    .two {
      grid-template-columns: 1fr;
    }
  }
</style>
