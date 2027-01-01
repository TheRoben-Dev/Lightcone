<script lang="ts">
  // One clip: the player (loop, speed, frame steps, full screen, next and previous) and its details.
  // A screenshot has the same page with the picture in the player's place.
  import { appear, fold } from '../lib/motion';
  import { locale, t } from '../lib/i18n.svelte';
  import { onDestroy } from 'svelte';
  import { openPerson, social, socialApi, talk } from '../lib/social.svelte';
  import { awards } from '../lib/awards.svelte';
  import AwardRow from '../components/AwardRow.svelte';
  import PeoplePicker from '../components/PeoplePicker.svelte';
  import { app } from '../lib/store.svelte';
  import { fmtTime } from '../lib/api';
  import { clipView as v, clipsApi, sourceOf, copyText, ago, isShot, nameOf, type Clip } from '../lib/clips.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import { tv } from '../lib/tv';
  import { music } from '../lib/music.svelte';
  import Icon from '../components/Icon.svelte';
  import ClipComments from '../components/ClipComments.svelte';
  import ClipLike from '../components/ClipLike.svelte';
  import Sheet from '../components/Sheet.svelte';
  import ShotStage from '../components/ShotStage.svelte';

  let { id, shot: asked = false }: { id: string; /** Its address says it's a screenshot. */ shot?: boolean } = $props();
  let clip = $state<Clip | null>(null);
  const shot = $derived(clip ? isShot(clip) : asked);
  /** Its own words stand in for a title it doesn't have. */
  const caption = $derived(!!clip && !clip.named && !!clip.description);
  const home = $derived(shot ? '/social' : '/clips');
  let error = $state('');
  let video = $state<HTMLVideoElement | null>(null);
  let stage = $state<HTMLElement | null>(null);
  let paused = $state(true);
  let time = $state(0);
  let length = $state(0);
  let bad = $state('');
  // On wide windows the comments stand beside the player.
  let room = $state(app.width - (app.size === 'regular' ? 232 : 0));
  const beside = $derived(room >= 1120 && !tv.on);

  const remember = (k: string, d: string) => { try { return localStorage.getItem('lc.clip.' + k) ?? d; } catch { return d; } };
  const keep = (k: string, x: string) => { try { localStorage.setItem('lc.clip.' + k, x); } catch { /* private mode */ } };
  let loop = $state(remember('loop', '1') === '1');
  let volume = $state(Number(remember('volume', '1')));
  let muted = $state(false);
  let rate = $state(1);
  const rates = [0.25, 0.5, 1, 1.5, 2];

  const src = $derived(clip ? sourceOf(clip) : null);
  const list = $derived(v.shown);
  const at = $derived(list.findIndex((c) => c.id === id));
  const prev = $derived(at > 0 ? list[at - 1] : null);
  const next = $derived(at >= 0 && at < list.length - 1 ? list[at + 1] : null);

  async function load() {
    try {
      clip = await clipsApi.one(id);
      talk.put(clip);
    } catch (e) {
      if (!clip) error = asked ? (e as Error).message.replace(/^That clip/, 'That screenshot') : (e as Error).message;
    }
  }
  load();
  // svelte-ignore state_referenced_locally
  if (!v.all && !asked) v.load().catch(() => {});
  const timer = setInterval(() => { if (!document.hidden && clip?.state === 'processing') load(); }, 2500);
  onDestroy(() => clearInterval(timer));

  $effect(() => {
    if (!video) return;
    video.volume = volume;
    video.muted = muted;
    video.playbackRate = rate;
    video.loop = loop;
  });
  // Start as the page opens. Browsers that refuse sound without a tap get it muted, with the button showing so.
  function ready() {
    const el = video;
    if (!el) return;
    length = el.duration;
    el.playbackRate = rate;
    el.play().catch((e: DOMException) => {
      if (e.name !== 'NotAllowedError') return;
      muted = true;
      el.muted = true;
      el.play().catch(() => {});
    });
  }
  // Smooth progress while playing; timeupdate alone only moves four times a second.
  $effect(() => {
    if (paused || !video) return;
    let raf = 0;
    const tick = () => { if (video) time = video.currentTime; raf = requestAnimationFrame(tick); };
    raf = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(raf);
  });

  function toggle() {
    if (!video) return;
    if (video.paused) video.play().catch(() => {});
    else video.pause();
  }
  function seek(t: number) {
    if (!video) return;
    video.currentTime = time = Math.min(Math.max(0, t), length || 0);
  }
  function step(dir: 1 | -1) {
    if (!video) return;
    video.pause();
    seek(video.currentTime + dir / (clip?.fps || 30));
  }
  function setLoop() { loop = !loop; keep('loop', loop ? '1' : '0'); }
  function setVolume(x: number) { volume = x; muted = x === 0; keep('volume', String(x)); }
  function faster(dir: 1 | -1) { rate = rates[Math.min(rates.length - 1, Math.max(0, rates.indexOf(rate) + dir))]; }
  function full() {
    const el = video as (HTMLVideoElement & { webkitEnterFullscreen?: () => void }) | null;
    if (document.fullscreenElement) document.exitFullscreen();
    else if (stage?.requestFullscreen) stage.requestFullscreen().catch(() => el?.webkitEnterFullscreen?.());
    else el?.webkitEnterFullscreen?.();   // iPhone: only the video itself can go full screen
  }
  const go = (c: Clip | null) => { if (c) app.navigate(c.url, true); };

  function key(e: KeyboardEvent) {
    const el = e.target as HTMLElement;
    if (shot || tv.on || e.ctrlKey || e.metaKey || e.altKey || el.closest('input, textarea, select, [role=dialog]') || editing) return;
    const k = e.key.toLowerCase();
    if (k === ' ' && el.closest('button')) return;   // the focused button's own press
    const f: Record<string, () => void> = {
      ' ': toggle, k: toggle, arrowleft: () => seek(time - 5), arrowright: () => seek(time + 5), ',': () => step(-1), '.': () => step(1),
      l: setLoop, m: () => (muted = !muted), f: full, n: () => go(next), p: () => go(prev), '<': () => faster(-1), '>': () => faster(1), home: () => seek(0),
    };
    if (f[k]) { e.preventDefault(); f[k](); }
  }

  // ---- controls fade in full screen
  let fs = $state(false);
  let idle = $state(false);
  let idleTimer = 0;
  function wake() {
    idle = false;
    clearTimeout(idleTimer);
    if (fs) idleTimer = window.setTimeout(() => (idle = !paused), 2500);
  }
  $effect(() => { void fs; void paused; wake(); return () => clearTimeout(idleTimer); });

  // ---- actions
  async function link() {
    if (await copyText(location.origin + clip!.url)) app.notify(clip!.private ? 'Link copied. Only you can open it while it’s private.' : 'Link copied. It opens for anyone signed in here.', 'good');
    else app.notify(location.origin + clip!.url);
  }
  let editing = $state<{ title: string; game: string; description: string; tags: string } | null>(null);
  async function save(e: Event) {
    e.preventDefault();
    if (!editing) return;
    try {
      clip = await clipsApi.edit(id, { title: editing.title, game: { name: editing.game }, description: editing.description, tags: editing.tags.split(',') });
      talk.put(clip);
      editing = null;
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  // ---- who can see it
  let choosing = $state(false);
  async function show(hide: boolean) {
    if (hide === clip!.private) return void (choosing = false);
    try {
      clip = await clipsApi.edit(id, { private: hide });
      talk.put(clip);
      choosing = false;
      app.notify(hide ? 'Private. Only you see it now.' : 'Public. Everyone who can see your page sees it now.', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  // ---- who was playing
  let tagging = $state<string[] | null>(null);
  async function put(f: () => Promise<Clip>, say?: string) {
    try {
      clip = await f();
      talk.put(clip);
      if (say) app.notify(say, 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function tag(e: Event) {
    e.preventDefault();
    const people = tagging!;
    tagging = null;
    await put(() => clipsApi.tag(id, people));
  }
  const answer = (state: 'shown' | 'quiet' | 'off') => put(() => clipsApi.answerTag(id, state), state === 'shown' ? (shot ? 'The screenshot is on your page too' : 'The clip is on your page too') : state === 'off' ? 'You’re not tagged any more' : 'It stays off your page');
  const pin = () => put(async () => ({ ...clip!, pinned: (await socialApi.pin('clip:' + id, !clip!.pinned)).pinned }), clip!.pinned ? 'Off your top shelf' : 'On your top shelf');
  async function remove() {
    if (!confirm(shot ? 'Delete this screenshot? It can be restored for 7 days.' : `Delete “${clip!.title}”? It can be restored for 7 days.`)) return;
    try {
      await clipsApi.remove(id);
      if (v.all) v.all = v.all.filter((c) => c.id !== id);
      social.drop(id);
      app.notify(shot ? 'Deleted. You’ll find it on the Clips page, under Recently deleted, for 7 days.' : 'Deleted. You’ll find it under Recently deleted for 7 days.', 'good');
      app.back(home);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const facts = $derived(clip ? [clip.width ? `${clip.width}×${clip.height}` : '', clip.fps ? `${Math.round(clip.fps)} fps` : '', clip.codec.toUpperCase().replace('H264', 'H.264'), fmtBytes(clip.size)].filter(Boolean).join(' · ') : '');
</script>

<svelte:window onkeydown={key} />
<svelte:document onfullscreenchange={() => (fs = !!document.fullscreenElement)} />

<div class="top"><button class="btn ghost" onclick={() => { app.back(home); }}><Icon name="back" />Back</button></div>

{#if error}
  <div in:appear class="msg"><p>{error}</p><button class="btn" onclick={() => app.navigate(home, true)}>{shot ? 'Go to Social' : 'All clips'}</button></div>
{:else}
  <div bind:clientWidth={room}><div in:appear class="page" class:beside>
    <div class="main">
    {#if shot}<ShotStage {clip} />{:else}<div class="stage chamfer" class:fs class:idle bind:this={stage} onpointermove={wake} role="group" aria-label="Clip player">
      <div class="screen" class:tall={!!clip && clip.height > clip.width}>
        {#if src && clip}
          {#key src}
            <!-- svelte-ignore a11y_media_has_caption -->
            <video
              bind:this={video}
              {src}
              poster={clip.thumb ? `/api/clips/${clip.id}/thumb` : undefined}
              playsinline
              preload="auto"
              onloadedmetadata={ready}
              onplay={() => { paused = false; music.pause(); }}
              onpause={() => (paused = true)}
              ontimeupdate={() => (time = video?.currentTime ?? 0)}
              onerror={() => (bad = 'This clip didn’t load.')}
              onclick={toggle}
              ondblclick={full}
            ></video>
          {/key}
          {#if bad}<div transition:fold class="cover"><p>{bad}</p><button class="btn" onclick={() => { bad = ''; video?.load(); }}>Try again</button></div>{/if}
        {:else if clip?.state === 'processing'}
          <div in:appear class="cover">
            <p>Preparing this clip</p>
            <span class="meter"><i style="width: {Math.round((clip.progress ?? 0) * 100)}%"></i></span>
            <p class="dim small">It plays here as soon as it’s ready.</p>
          </div>
        {:else if clip}
          <div in:appear class="cover"><p>{clip.error ?? 'This clip can’t be played here.'}</p><a class="btn" href="/api/clips/{clip.id}/video?download=true" download>Download the original</a></div>
        {:else}
          <div class="skeleton fill"></div>
        {/if}
      </div>
      {#if src}
        <div transition:fold class="ctl">
          <input class="seek" type="range" min="0" max={length || 1} step="0.001" value={time} style="--p: {length ? (time / length) * 100 : 0}%" oninput={(e) => seek(Number(e.currentTarget.value))} aria-label="Position" aria-valuetext={fmtTime(time)} />
          <div class="btns">
            <button class="c" onclick={() => go(prev)} disabled={!prev} aria-label="Previous clip" title="Previous clip (P)"><Icon name="skip-back" size={19} /></button>
            <button class="c main" onclick={toggle} aria-label={paused ? 'Play' : 'Pause'} title="Play or pause (Space)"><Icon name={paused ? 'play' : 'pause'} size={24} /></button>
            <button class="c" onclick={() => go(next)} disabled={!next} aria-label="Next clip" title="Next clip (N)"><Icon name="skip-fwd" size={19} /></button>
            <span class="time">{fmtTime(time)} <span class="dim">/ {fmtTime(length)}</span></span>
            <span class="gap"></span>
            <button class="c" onclick={() => step(-1)} aria-label="Back one frame" title="Back one frame (,)"><Icon name="frame-back" size={19} /></button>
            <button class="c" onclick={() => step(1)} aria-label="Forward one frame" title="Forward one frame (.)"><Icon name="frame-fwd" size={19} /></button>
            <button class="c txt" onclick={() => (rate = rates[(rates.indexOf(rate) + 1) % rates.length])} aria-label="Speed {rate}" title="Speed (&lt; and &gt;)">{rate}×</button>
            <button class="c" class:on={loop} aria-pressed={loop} onclick={setLoop} aria-label="Loop" title="Loop (L)"><Icon name="repeat" size={19} /></button>
            <button class="c" onclick={() => { if (muted && volume === 0) setVolume(1); else muted = !muted; }} aria-label={muted ? 'Sound on' : 'Mute'} title="Mute (M)"><Icon name={muted ? 'mute' : 'audio'} size={19} /></button>
            <input class="vol" type="range" min="0" max="1" step="0.05" value={muted ? 0 : volume} style="--p: {(muted ? 0 : volume) * 100}%" oninput={(e) => setVolume(Number(e.currentTarget.value))} aria-label="Volume" />
            <button class="c full" onclick={full} aria-label="Full screen" title="Full screen (F)"><Icon name="expand" size={19} /></button>
          </div>
        </div>
      {/if}
    </div>{/if}

    {#if clip}
      <div transition:fold class="info">
        <div class="head">
          <h1 class:cap={caption} translate="no">{caption ? clip.description : nameOf(clip)}</h1>
          <div class="acts">
            <ClipLike {clip} onchange={(c) => (clip = c)} />
            {#if !clip.mine && !tv.on && clip.by.username}<button class="btn ghost round" onclick={() => (awards.on = { about: 'clip:' + clip!.id, to: clip!.by.name, mine: false, given: awards.of('clip:' + clip!.id, clip!.awards) })} aria-label="Give an award" title="Give an award"><Icon name="award" size={20} /></button>{/if}
            {#if clip.mine}
              <button transition:fold class="btn" onclick={() => (choosing = true)} aria-label="Who can see it" title="Who can see it">{#key clip.private}<span in:appear class="vis"><Icon name={clip.private ? 'lock' : 'people'} size={18} />{clip.private ? 'Private' : 'Public'}</span>{/key}</button>
            {/if}
            {#if clip.mine && !tv.on}<button class="btn ghost round" onclick={() => (tagging = clip!.with.map((w) => w.id))} aria-label="Who was playing" title="Who was playing"><Icon name="people" size={20} /></button>{/if}
            {#if !clip.private && (clip.mine || clip.tagged === 'shown') && !tv.on}<button class="btn ghost round" class:on={clip.pinned} aria-pressed={clip.pinned} onclick={pin} aria-label={clip.pinned ? 'Take it off your top shelf' : 'Pin to your top shelf'} title={clip.pinned ? 'Take it off your top shelf' : 'Pin to your top shelf'}><Icon name="pin" size={19} /></button>{/if}
            <button class="btn" class:round={app.size === 'compact'} class:ghost={app.size === 'compact'} onclick={link} aria-label="Copy link" title="Copy link"><Icon name="link" size={18} />{#if app.size !== 'compact'}Copy link{/if}</button>
            {#if !tv.on}<a transition:fold class="btn ghost round" href="/api/clips/{clip.id}/video?download=true" download aria-label="Download the original" title="Download the original"><Icon name="update" size={19} /></a>{/if}
            {#if clip.canEdit}
              <button transition:fold class="btn ghost round" onclick={() => (editing = { title: clip!.named ? clip!.title : '', game: clip!.game ?? '', description: clip!.description ?? '', tags: clip!.tags.join(', ') })} aria-label="Edit" title="Edit"><Icon name="edit" size={19} /></button>
              <button transition:fold class="btn ghost round" onclick={remove} aria-label="Delete" title="Delete"><Icon name="trash" size={19} /></button>
            {/if}
          </div>
        </div>
        <p class="meta">
          {#if clip.game && shot}<span transition:fold class="gm" translate="no">{clip.game}</span> · {:else if clip.game}<button transition:fold class="lnk" onclick={() => { v.game = clip!.game!; v.by = ''; v.seen = ''; v.q = ''; app.navigate('/clips'); }}>{clip.game}</button> · {/if}
          <span class="dim">Shared by</span> <button class="lnk" onclick={() => openPerson(clip!.by)} translate="no">{clip.by.name}</button>
          <span class="dim">{ago(clip.added)}</span>
        </p>
        {#if clip.with.length}<div transition:fold>{#if clip.with.length}<p class="with"><span class="dim">with</span> {#each clip.with as w, i (w.id)}{i ? ', ' : ''}<button onclick={() => openPerson(w)} translate="no">{w.name}</button>{/each}</p>{/if}</div>{/if}
        {#if clip.tagged}
          <div transition:fold class="asked panel">
            <p>{clip.tagged === 'asked' ? (shot ? 'You’re tagged in this screenshot. Show it on your page too?' : 'You’re tagged in this clip. Show it on your page too?') : clip.tagged === 'shown' ? 'It’s on your page too.' : 'You’re tagged here.'}</p>
            <div>
              {#if clip.tagged !== 'shown'}<button class="btn primary" onclick={() => answer('shown')}>Show it on my page</button>{/if}
              {#if clip.tagged !== 'quiet'}<button class="btn" onclick={() => answer('quiet')}>{clip.tagged === 'shown' ? 'Take it off my page' : 'Not on my page'}</button>{/if}
              <button class="btn ghost" onclick={() => answer('off')}>Remove my tag</button>
            </div>
          </div>
        {/if}
        <div class="medals"><AwardRow about={'clip:' + clip.id} given={clip.awards} to={clip.by.name} mine={clip.mine} size={32} /></div>
        {#if clip.description && !caption}<p transition:fold class="desc">{clip.description}</p>{/if}
        {#if clip.tags.length}<p transition:fold class="tags">{#each clip.tags as tag_}<button class="tagb" disabled={shot} onclick={() => { v.q = tag_; v.game = ''; v.by = ''; v.seen = ''; app.navigate('/clips'); }}>#{tag_}</button>{/each}</p>{/if}
        <p class="dim small">{shot ? 'Taken' : 'Recorded'} {new Date(clip.captured).toLocaleString(locale(), { dateStyle: 'medium', timeStyle: 'short' })} · {facts}{clip.via ? ` · ${t(`from ${clip.via}`)}` : ''}</p>
        {#if clip.state === 'processing' && src}<p transition:fold class="dim small">Making a version for devices that can’t play this format{clip.progress ? ` (${Math.round(clip.progress * 100)}%)` : ''}.</p>{/if}
      </div>
    {/if}
    </div>
    {#if clip}
      <section class="talk" class:panel={beside}>
        <h2 class="label">Comments{#if clip.comments}<span transition:fold class="dim">{clip.comments}</span>{/if}</h2>
        {#key beside}<ClipComments {clip} chat={beside} onchange={(c) => (clip = c)} />{/key}
      </section>
    {/if}
  </div></div>
{/if}

<Sheet open={choosing} onclose={() => (choosing = false)} title={shot ? 'Who can see this screenshot?' : 'Who can see this clip?'}>
  {#if clip}
    {#each [false, true] as hide}
      <button class="opt" class:on={clip.private === hide} aria-pressed={clip.private === hide} onclick={() => show(hide)}>
        <Icon name={hide ? 'lock' : 'people'} size={21} />
        <span class="ot"><b>{hide ? 'Private' : 'Public'}</b><span class="dim">{hide ? 'Only you. It disappears for everyone else, admins too.' : 'Everyone who can see your page.'}</span></span>
        {#if clip.private === hide}<span in:appear><Icon name="check" size={20} /></span>{/if}
      </button>
    {/each}
  {/if}
</Sheet>

<Sheet open={!!tagging} onclose={() => (tagging = null)} title="Who was playing?">
  {#if tagging}
    <form class="form" onsubmit={tag}>
      <p class="dim small">They get a notification, and decide themselves whether it shows on their page too.</p>
      <PeoplePicker bind:to={tagging} had={clip?.with ?? []} seers none="You can tag people you follow and people who follow you. Nobody yet." />
      <button class="btn primary">Save</button>
    </form>
  {/if}
</Sheet>

<Sheet open={!!editing} onclose={() => (editing = null)} title={shot ? 'Edit screenshot' : 'Edit clip'}>
  {#if editing}
    <form transition:fold class="form" onsubmit={save}>
      <label><span class="dim">Caption</span><textarea class="input area" maxlength="2000" rows="3" placeholder="Say something about it" bind:value={editing.description}></textarea></label>
      <label><span class="dim">Title</span><input class="input" maxlength="140" placeholder="None" bind:value={editing.title} /></label>
      <label><span class="dim">Game</span><input class="input" maxlength="80" list="edit-games" bind:value={editing.game} /></label>
      <datalist id="edit-games">{#each v.games as g}<option value={g.name}></option>{/each}</datalist>

      <label><span class="dim">Tags, separated by commas</span><input class="input" bind:value={editing.tags} /></label>
      <button class="btn primary">Save</button>
    </form>
  {/if}
</Sheet>

<style>
  .top { padding: calc(8px + var(--safe-top)) calc(var(--gutter) - 14px) 4px; }
  .page { padding: 0 var(--gutter) 30px; max-width: 1280px; }
  .with { margin: 4px 0 0; font-size: 14.5px; }
  .with button { font-weight: 600; }
  @media (hover: hover) { .with button:hover { text-decoration: underline; text-underline-offset: 3px; } }
  .asked { display: grid; gap: 12px; margin: 12px 0 4px; padding: 14px 16px; border-radius: var(--radius-lg); }
  .asked p { margin: 0; }
  .asked > div { display: flex; flex-wrap: wrap; gap: 8px; }
  .medals:not(:empty) { margin: 10px 0 4px; }
  .stage { border-radius: var(--radius); overflow: hidden; background: #000; color: #fff; animation: rise 0.45s var(--ease) both; }
  .screen { position: relative; aspect-ratio: 16/9; max-height: calc(100dvh - 250px); width: 100%; }
  video { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
  .cover { position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 14px; padding: 20px; text-align: center; background: rgba(0, 0, 0, 0.7); }
  .cover p { margin: 0; }
  .cover .dim { color: rgba(255, 255, 255, 0.65); }
  .cover .btn { color: var(--text); }
  .meter { width: min(260px, 70%); height: 5px; border-radius: 3px; background: rgba(255, 255, 255, 0.18); overflow: hidden; }
  .meter i { display: block; height: 100%; background: var(--accent); transition: width 0.6s var(--ease); }
  .fill { position: absolute; inset: 0; }
  .ctl { padding: 4px 10px 8px; background: #0d0c0e; transition: opacity 0.3s; }
  .btns { display: flex; align-items: center; gap: 2px; }
  .gap { flex: 1; }
  .c { display: inline-grid; place-items: center; width: 42px; height: 42px; border-radius: 999px; color: rgba(255, 255, 255, 0.82); transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .c:active { transform: scale(0.92); }
  .c:disabled { opacity: 0.28; }
  .c.on { color: var(--accent-text); }
  .c.txt { font-size: 14px; font-weight: 700; width: 50px; font-variant-numeric: tabular-nums; }
  @media (hover: hover) { .c:hover:not(:disabled) { background: rgba(255, 255, 255, 0.1); color: #fff; } }
  .time { margin-left: 8px; font-size: 13.5px; font-variant-numeric: tabular-nums; white-space: nowrap; }
  .time .dim { color: rgba(255, 255, 255, 0.5); }
  input[type='range'] {
    appearance: none;
    -webkit-appearance: none;
    height: 26px;
    margin: 0;
    background: linear-gradient(to right, var(--accent) var(--p), rgba(255, 255, 255, 0.2) var(--p)) center / 100% 4px no-repeat;
    cursor: pointer;
    touch-action: none;
  }
  input[type='range']::-webkit-slider-thumb { -webkit-appearance: none; width: 14px; height: 14px; border-radius: 50%; background: #fff; border: 0; }
  input[type='range']::-moz-range-thumb { width: 14px; height: 14px; border-radius: 50%; background: #fff; border: 0; }
  .seek { display: block; width: 100%; }
  .vol { width: 84px; margin-right: 6px; }
  @media (max-width: 720px), (hover: none) { .vol { display: none; } }
  @media (max-width: 480px) {
    .ctl { padding: 4px 6px 8px; }
    .btns { flex-wrap: wrap; justify-content: space-between; }
    .time { order: -2; width: calc(100% - 60px); margin: 0 6px; }
    .full { order: -1; }
    .screen.tall { aspect-ratio: 4/5; }
    .gap { display: none; }
    .c { width: 38px; }
    .c.txt { width: 42px; }
  }
  .stage.fs { display: flex; flex-direction: column; border-radius: 0; clip-path: none; animation: none; }
  .stage.fs .screen { flex: 1; max-height: none; aspect-ratio: auto; }
  .stage.fs .ctl { position: absolute; left: 0; right: 0; bottom: 0; padding: 30px 20px calc(14px + var(--safe-bottom)); background: linear-gradient(transparent, rgba(0, 0, 0, 0.8)); }
  .stage.fs.idle { cursor: none; }
  .stage.fs.idle .ctl { opacity: 0; }
  .info { padding: 18px 2px 0; }
  .head { display: flex; justify-content: space-between; align-items: flex-start; gap: 10px 16px; flex-wrap: wrap; }
  h1 { margin: 6px 0 0; font-size: clamp(20px, 2.6vw, 27px); line-height: 1.2; flex: 1 1 260px; overflow-wrap: anywhere; }
  .acts { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; }
  .page.beside { display: grid; grid-template-columns: minmax(0, 1fr) clamp(330px, 26%, 420px); gap: 20px; max-width: 1760px; }
  .main { min-width: 0; }
  .talk { margin-top: 28px; padding: 0 2px; max-width: 720px; }
  .beside .talk { position: sticky; top: calc(14px + var(--safe-top)); display: flex; flex-direction: column; height: min(calc(100dvh - 90px), 860px); margin: 0; padding: 0; border-radius: var(--radius-lg); overflow: hidden; }
  .beside h2 { margin: 0; padding: 16px 16px 10px; font-size: 17px; }
  h2 { display: flex; gap: 10px; margin: 0 0 14px; font-size: 19px; }
  @media (max-width: 480px) { .acts { gap: 2px; } .acts .btn:not(.round) { padding: 0 13px; } .acts .btn.round { width: 40px; } }
  .vis { display: inline-flex; align-items: center; gap: 8px; }
  .opt { display: flex; align-items: center; gap: 14px; width: 100%; min-height: 64px; padding: 10px 12px; border-radius: var(--radius); text-align: left; transition: background-color 0.2s; }
  .opt.on { background: var(--panel-hi); color: var(--accent-text); }
  .ot { flex: 1; display: grid; gap: 3px; font-size: 16px; }
  .ot .dim { font-size: 13.5px; line-height: 1.35; }
  h1.cap { font-size: clamp(17px, 1.6vw, 19px); font-weight: 500; line-height: 1.5; letter-spacing: 0; white-space: pre-wrap; max-width: 72ch; }
  .gm { font-weight: 600; }
  .meta { margin: 8px 0 0; font-size: 15px; }
  .lnk { font-weight: 600; color: var(--accent-text); min-height: 32px; }
  .desc { white-space: pre-wrap; overflow-wrap: anywhere; line-height: 1.5; margin: 12px 0 0; max-width: 72ch; }
  .tags { display: flex; flex-wrap: wrap; gap: 6px 12px; margin: 10px 0 0; }
  .tagb { color: var(--dim); font-size: 14px; min-height: 30px; }
  .small { font-size: 13px; line-height: 1.5; margin: 12px 0 0; }
  .form { display: grid; gap: 14px; }
  .form label { display: grid; gap: 6px; font-size: 13px; }
  .area { padding: 12px 14px; resize: vertical; }
  .msg { display: flex; flex-direction: column; align-items: center; gap: 14px; padding: 16vh var(--gutter); text-align: center; }
</style>
