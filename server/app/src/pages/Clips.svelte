<script lang="ts">
  // Shared game clips, newest first. Nothing here touches the movie and show library.
  import { appear, flow, fold } from '../lib/motion';
  import { onDestroy } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { clipView as v, clipQueue, clipsApi, ago, type Clip, type ClipSend } from '../lib/clips.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import ClipTile from '../components/ClipTile.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';

  const sorts = { added: 'Newest shared', captured: 'Newest recorded', longest: 'Longest' } as const;
  let sheet = $state(false);
  let error = $state('');
  let limit = $state(60);
  let more = $state<HTMLElement | null>(null);

  async function load() {
    try {
      await v.load();
      app.clips = !!v.info?.enabled;
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  load();
  // While clips are being prepared, keep the list moving.
  const timer = setInterval(() => {
    if (!document.hidden && v.all?.some((c) => c.state === 'processing')) load();
  }, 4000);
  onDestroy(() => clearInterval(timer));

  const shown = $derived(v.shown);
  const filtered = $derived(!!(v.game || v.by || v.q.trim()));
  $effect(() => {
    void v.game;
    void v.by;
    void v.q;
    limit = 60;
  });
  $effect(() => {
    if (!more) return;
    const io = new IntersectionObserver((e) => e[0].isIntersecting && (limit += 60), { rootMargin: '600px' });
    io.observe(more);
    return () => io.disconnect();
  });
  const who = $derived(v.people.find((p) => p.id === v.by)?.name);

  // ---- adding clips
  let input = $state<HTMLInputElement | null>(null);
  let adding = $state<{ file: File; title: string }[]>([]);
  let game = $state('');
  let over = $state(false);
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
    game = v.game;
    if (input) input.value = '';
  }
  function share(e: Event) {
    e.preventDefault();
    clipQueue.add(adding.map((a) => ({ ...a, game })));
    adding = [];
  }
  const pct = (s: ClipSend) => Math.round((s.sent / Math.max(1, s.file.size)) * 100);

  // ---- deleted clips
  let bin = $state<Clip[] | null>(null);
  async function openBin() {
    sheet = false;
    try {
      bin = await clipsApi.deleted();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function act(c: Clip, forever: boolean) {
    if (forever && !confirm(`Delete “${c.title}” for good? This can’t be undone.`)) return;
    try {
      if (forever) await clipsApi.remove(c.id, true);
      else await clipsApi.restore(c.id);
      bin = (bin ?? []).filter((x) => x.id !== c.id);
      load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<svelte:window
  ondragover={(e) => { if (v.info?.mayShare && e.dataTransfer?.types.includes('Files')) { e.preventDefault(); over = true; } }}
  ondragleave={(e) => { if (!e.relatedTarget) over = false; }}
  ondrop={(e) => { if (over) { e.preventDefault(); over = false; pick(e.dataTransfer?.files); } }}
/>

<PageHeader title="Clips">
  {#snippet actions()}
    {#if v.all}
      <button transition:fold class="btn ghost" onclick={() => { sheet = true; }} aria-label="Sort and filter">
        <Icon name="sort" size={20} />{#if app.size !== 'compact'}<span transition:fold>{sorts[v.sort]}</span>{/if}
      </button>
    {/if}
    {#if v.info?.mayShare}
      <button transition:fold class="btn" class:round={app.size === 'compact'} onclick={() => input?.click()} aria-label="Add clip"><Icon name="plus" size={18} />{#if app.size !== 'compact'}Add clip{/if}</button>
      <input transition:fold bind:this={input} type="file" accept="video/*,.mkv,.ts,.m2ts,.mts,.flv" multiple hidden onchange={() => pick(input?.files)} />
    {/if}
  {/snippet}
</PageHeader>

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

{#if v.all && v.all.length > 0}
  <div transition:fold class="bar">
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search clips" aria-label="Search clips" bind:value={v.q} /></label>
    {#if v.games.length > 1 || v.game}
      <div transition:fold class="chips scroll-x">
        <button class="chip" class:on={!v.game} onclick={() => { v.game = ''; }}>All games</button>
        {#each v.games as g (g.id)}
          <button class="chip" class:on={v.game === g.id} onclick={() => { v.game = v.game === g.id ? '' : g.id; }}>{g.name}<span class="n">{g.n}</span></button>
        {/each}
      </div>
    {/if}
    {#if v.by}
      <button transition:fold class="chip on person" onclick={() => (v.by = '')} aria-label="Stop filtering by {who}">Shared by {who}<Icon name="x" size={14} /></button>
    {/if}
  </div>
{/if}

{#if error && !v.all}
  <div in:appear class="empty"><p>{error}</p><button class="btn" onclick={load}>Try again</button></div>
{:else if v.all === null}
  <div in:appear class="grid">{#each Array(8) as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{:else if v.info && !v.info.enabled}
  <div in:appear class="empty">
    <Icon name="gamepad" size={44} stroke={1.4} />
    <p>Game clips are off on this server.</p>
    {#if app.isAdmin}<button transition:fold class="btn primary" onclick={() => app.navigate('/settings/clips')}>Set up game clips</button>{/if}
  </div>
{:else if v.all.length === 0}
  <div in:appear class="empty">
    <Icon name="gamepad" size={44} stroke={1.4} />
    <p>No clips yet.</p>
    {#if v.info?.mayShare}
      <p transition:fold class="dim">Send them from Savefile, or add a video here.</p>
      <div transition:fold class="btns">
        <button class="btn primary" onclick={() => app.navigate('/settings/clips')}>Connect Savefile</button>
        <button class="btn" onclick={() => input?.click()}>Add clip</button>
      </div>
    {/if}
  </div>
{:else if shown.length === 0}
  <div in:appear class="empty">
    <p>No clips match.</p>
    {#if filtered}<button transition:fold class="btn" onclick={() => { v.game = ''; v.by = ''; v.q = ''; }}>Show all clips</button>{/if}
  </div>
{:else}
  <div in:appear class="grid" use:flow>
    {#each shown.slice(0, limit) as c, i (c.id)}<ClipTile clip={c} />{/each}
  </div>
  {#if shown.length > limit}<div bind:this={more} class="more"></div>{/if}
{/if}

{#if over}<div transition:fold class="drop"><span>Drop to share</span></div>{/if}

<Sheet open={sheet} onclose={() => (sheet = false)} title="Sort and filter">
  <h4 class="label dim">Sort by</h4>
  <div class="wrap">
    {#each Object.entries(sorts) as [id, label]}
      <button class="chip" class:on={v.sort === id} onclick={() => { v.sort = id as keyof typeof sorts; }}>{label}</button>
    {/each}
  </div>
  <h4 class="label dim">Shared by</h4>
  <div class="wrap">
    <button class="chip" class:on={!v.by} onclick={() => { v.by = ''; }}>Everyone</button>
    {#each v.people as p (p.id)}
      <button class="chip" class:on={v.by === p.id} onclick={() => { v.by = p.id; }}>{p.name}<span class="n">{p.n}</span></button>
    {/each}
  </div>
  {#if v.info?.mayShare}
    <button transition:fold class="btn ghost binbtn" onclick={openBin}><Icon name="trash" size={18} />Recently deleted</button>
  {/if}
</Sheet>

<Sheet open={adding.length > 0} onclose={() => (adding = [])} title={adding.length === 1 ? 'Share a clip' : `Share ${adding.length} clips`}>
  <form class="form" onsubmit={share}>
    {#each adding as a}
      <label><span class="dim">{adding.length === 1 ? 'Title' : a.file.name}</span><input class="input" maxlength="140" bind:value={a.title} /></label>
    {/each}
    <label><span class="dim">Game</span><input class="input" maxlength="80" list="clip-games" bind:value={game} placeholder="Optional" /></label>
    <datalist id="clip-games">{#each v.games as g}<option value={g.name}></option>{/each}</datalist>
    <button class="btn primary">Share with everyone here</button>
  </form>
</Sheet>

<Sheet open={bin !== null} onclose={() => (bin = null)} title="Recently deleted">
  {#if bin?.length === 0}
    <p in:appear class="dim none">Nothing here. Deleted clips stay for 7 days.</p>
  {:else}
    {#each bin ?? [] as c (c.id)}
      <div transition:fold class="q">
        <span class="qt"><span class="name" translate="no">{c.title}</span><span class="dim small" translate="no">{c.by.name} · deleted {ago(c.deleted!)} · {fmtBytes(c.size)}</span></span>
        <button class="btn small" onclick={() => act(c, false)}>Restore</button>
        <button class="btn round ghost" onclick={() => act(c, true)} aria-label="Delete {c.title} for good"><Icon name="trash" size={18} /></button>
      </div>
    {/each}
  {/if}
</Sheet>

<style>
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(100%, 260px), 1fr));
    gap: 24px 16px;
    padding: 6px var(--gutter) 30px;
  }
  .ph { aspect-ratio: 16/9; border-radius: var(--radius); }
  .more { height: 1px; }
  .bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 10px 12px;
    padding: 0 var(--gutter) 16px;
  }
  .find {
    position: relative;
    flex: 1 1 220px;
    max-width: 340px;
    color: var(--dim);
  }
  .find :global(svg) { position: absolute; left: 13px; top: 13px; pointer-events: none; }
  .find .input { min-height: 44px; padding-left: 40px; color: var(--text); font-size: 16px; }
  @media (max-width: 599px) { .find { max-width: none; flex-basis: 100%; } }
  .chips { display: flex; gap: 8px; flex: 1 1 300px; min-width: 0; }
  .wrap { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 8px; }
  .chip {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    flex: none;
    min-height: 40px;
    padding: 0 15px;
    border-radius: 999px;
    background: var(--panel-hi);
    border: 1px solid var(--line);
    font-size: 14.5px;
    font-weight: 600;
    white-space: nowrap;
    transition: background-color 0.2s, color 0.2s, transform 0.15s;
  }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .n { opacity: 0.6; font-size: 12.5px; font-variant-numeric: tabular-nums; }
  h4 { margin: 10px 4px 8px; font-size: 13px; font-weight: 600; }
  .binbtn { margin-top: 10px; padding-left: 4px; }
  .empty {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 12px;
    padding: 12vh var(--gutter);
    text-align: center;
  }
  .empty p { margin: 0; }
  .empty > :global(svg) { color: var(--dim); }
  .btns { display: flex; flex-wrap: wrap; justify-content: center; gap: 10px; margin-top: 6px; }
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
  .form label { display: grid; gap: 6px; font-size: 13px; min-width: 0; }
  .form label span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .none { margin: 4px 4px 12px; }
  .drop {
    position: fixed;
    inset: 0;
    z-index: 80;
    display: grid;
    place-items: center;
    pointer-events: none;
    background: color-mix(in srgb, var(--bg) 78%, transparent);
    font-size: 24px;
    font-weight: 700;
    animation: fade 0.2s;
  }
</style>
