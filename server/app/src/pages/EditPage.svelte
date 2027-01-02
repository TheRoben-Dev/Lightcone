<script lang="ts">
  // Your own page, as others will see it: picture, banner, a few words, favourites, and who gets in.
  import { avatarColors, api } from '../lib/api';
  import { fresh, peek } from '../lib/cache';
  import { app } from '../lib/store.svelte';
  import { clipView } from '../lib/clips.svelte';
  import { pagePath, shrink, social, socialApi, socialPaths, type MyPage } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import Avatar from '../components/Avatar.svelte';
  import Cover from '../components/Cover.svelte';
  import Icon from '../components/Icon.svelte';
  import Sheet from '../components/Sheet.svelte';
  import TitlePicker from '../components/TitlePicker.svelte';
  import Toggle from '../components/Toggle.svelte';
  import WatchingSettings from '../components/WatchingSettings.svelte';

  let me = $state.raw<MyPage | null>(peek<MyPage>(socialPaths.me) ?? null);
  let bio = $state('');
  let name = $state(app.account?.name ?? '');
  let error = $state('');
  let busy = $state(false);
  let picking = $state(false);
  let banners = $state(false);
  let faceInput = $state<HTMLInputElement | null>(null);
  let bannerInput = $state<HTMLInputElement | null>(null);
  let touched = false;
  // svelte-ignore state_referenced_locally
  bio = me?.bio ?? '';
  fresh<MyPage>(socialPaths.me).then((r) => {
    if (!r) return;
    me = r.data;
    if (!touched) bio = r.data.bio;
  }).catch((e) => (error = (e as Error).message));
  if (app.clips && !clipView.all) void clipView.load().catch(() => {});

  const mine = $derived((clipView.all ?? []).filter((c) => c.mine && c.thumb).slice(0, 12));
  const face = $derived(app.account ? { ...app.account, name: name.trim() || app.account.name, picture: me?.picture } : null);

  async function run(go: () => Promise<MyPage>, said?: string) {
    busy = true;
    try {
      me = await go();
      if (app.account) app.account = { ...app.account, picture: me.picture };
      if (said) app.notify(said, 'good');
      app.dirty++;
      return true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      return false;
    } finally {
      busy = false;
    }
  }
  async function setFace(files: FileList | null | undefined) {
    const f = files?.[0];
    if (faceInput) faceInput.value = '';
    if (f) await run(async () => socialApi.setPicture(await shrink(f, 512, 512)), 'Picture changed');
  }
  async function setBanner(from: Blob | undefined) {
    if (bannerInput) bannerInput.value = '';
    if (from && (await run(async () => socialApi.setBanner(await shrink(from, 1920, 480)), 'Banner changed'))) banners = false;
  }
  const fromClip = async (id: string) => setBanner(await (await fetch(`/api/clips/${id}/thumb`)).blob());

  async function look(patch: { displayName?: string; color?: number }) {
    try {
      app.account = await api.saveMe(patch);
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      name = app.account?.name ?? '';
    }
  }
  let timer = 0;
  function typed() {
    touched = true;
    clearTimeout(timer);
    timer = window.setTimeout(saveBio, 900);
  }
  function saveBio() {
    clearTimeout(timer);
    if (touched && bio.trim() !== me?.bio) void run(() => socialApi.saveMe({ bio }));
    touched = false;
  }
  const favorites = (ids: string[]) => run(() => socialApi.saveMe({ favorites: ids }));
  function done() {
    saveBio();
    app.back(app.account ? pagePath(app.account.username) : '/social');
  }
</script>

<div class="top"><button class="btn ghost" onclick={done}><Icon name="back" />Back</button></div>
<div class="page">
  <h1 class="label">Edit my page</h1>
  {#if error && !me}<p class="dim">{error}</p>{/if}
  {#if me && face && app.account}
    <div in:appear class="cols">
      <div class="sp">
        <div class="group panel padded pics">
          <div class="pic"><Avatar account={face} size={84} />
            <div class="col"><b>Picture</b><div class="btns"><button class="btn" disabled={busy} onclick={() => faceInput?.click()}><Icon name="image" size={18} />Choose a picture</button>{#if me.picture}<button transition:fold class="btn ghost" disabled={busy} onclick={() => run(() => socialApi.dropPicture())}>Remove</button>{/if}</div></div>
          </div>
          <input bind:this={faceInput} type="file" accept="image/*" hidden onchange={() => setFace(faceInput?.files)} />
          {#if !me.picture}
            <div transition:fold class="colors" role="radiogroup" aria-label="Colour">
              {#each avatarColors as c, i}<button class="dot" class:on={app.account.color === i} style="--c: {c}" role="radio" aria-checked={app.account.color === i} onclick={() => look({ color: i })} aria-label="Colour {i + 1}"></button>{/each}
            </div>
          {/if}
          <div class="banrow">
            <button class="ban" style="--c: {avatarColors[app.account.color % avatarColors.length]}" onclick={() => (banners = true)} aria-label="Change the banner">{#if me.banner}<img in:appear src={me.banner} alt="" />{/if}<span><Icon name="image" size={18} />Change the banner</span></button>
          </div>
        </div>

        <div class="group panel padded">
          <label class="field"><span class="dim">Name</span><input class="input" maxlength="40" bind:value={name} onchange={() => (name.trim() ? look({ displayName: name.trim() }) : (name = app.account!.name))} /></label>
          <label class="field"><span class="dim lab"><span>About you</span><span class="num" translate="no">{bio.length}/120</span></span><input class="input" maxlength="120" bind:value={bio} oninput={typed} onblur={saveBio} placeholder="A line about you. Optional." /></label>
        </div>

        <h3>Favorites</h3>
        <div class="group panel padded">
          <p class="dim">Up to four movies or shows that say something about you.</p>
          <div class="favs" use:flow>
            {#each me.favorites as f (f.itemId)}
              <div class="fav"><span class="art">{#if f.poster}<Cover src={f.poster} />{:else}<span translate="no">{f.title}</span>{/if}</span><button class="off" disabled={busy} onclick={() => favorites(me!.favorites.filter((x) => x !== f).map((x) => x.itemId))} aria-label="Remove {f.title}"><Icon name="x" size={16} /></button></div>
            {/each}
            {#if me.favorites.length < 4}<button class="fav art add" onclick={() => (picking = true)} aria-label="Add a favorite"><Icon name="plus" size={26} /></button>{/if}
          </div>
        </div>

        <h3>Who sees it</h3>
        <div class="group panel">
          <Toggle label="Private page" hint={me.private ? 'People ask to follow you. Only followers you accept see your clips, reviews and tickets, in Social, in Clips and here.' : 'Anyone on this Lightcone can follow you and see what you share.'} checked={me.private} onchange={(on) => void run(() => socialApi.saveMe({ private: on }))} />
          <Toggle label="Date and seat on shared tickets" hint={me.hideDates ? 'Shared tickets leave out the date and seat.' : 'Shared tickets show when you watched the movie.'} checked={!me.hideDates} onchange={(on) => void run(() => socialApi.saveMe({ hideDates: !on }))} />
          <WatchingSettings />
        </div>
      </div>

      <aside aria-label="Preview">
        <h3>How others see it</h3>
        <div class="card panel">
          <div class="pban" style="--c: {avatarColors[app.account.color % avatarColors.length]}">{#if me.banner}<img src={me.banner} alt="" />{/if}</div>
          <div class="pin">
            <span class="face"><Avatar account={face} size={76} /></span>
            <b class="nm" translate="no">{face.name}</b>
            <span class="dim sub"><span translate="no">{app.account.username}</span>{#if me.private}<span transition:fold class="pv"><Icon name="lock" size={13} />Private</span>{/if}</span>
            {#if bio.trim()}<p transition:fold translate="no">{bio}</p>{/if}
            {#if me.private}<div transition:fold class="dim shut"><Icon name="lock" size={18} /><span>Followers you accept see the rest.</span></div>
            {:else if me.favorites.length}<div transition:fold class="pf">{#each me.favorites as f (f.itemId)}<span class="art">{#if f.poster}<Cover src={f.poster} />{/if}</span>{/each}</div>{/if}
          </div>
        </div>
        <button class="btn primary" onclick={done}>Done</button>
      </aside>
    </div>
  {/if}
</div>

<Sheet open={banners} onclose={() => (banners = false)} title="Banner" wide>
  <div class="sheet">
    <div class="btns">
      <button class="btn primary" disabled={busy} onclick={() => bannerInput?.click()}><Icon name="image" size={18} />Choose a picture</button>
      {#if me?.banner}<button class="btn" disabled={busy} onclick={async () => { if (await run(() => socialApi.dropBanner())) banners = false; }}>No banner</button>{/if}
    </div>
    <input bind:this={bannerInput} type="file" accept="image/*" hidden onchange={() => setBanner(bannerInput?.files?.[0])} />
    {#if mine.length}
      <h4 class="dim">From your clips</h4>
      <div class="thumbs">{#each mine as c (c.id)}<button disabled={busy} onclick={() => fromClip(c.id)} aria-label={c.title} data-raw><img src="/api/clips/{c.id}/thumb" alt="" loading="lazy" /></button>{/each}</div>
    {/if}
  </div>
</Sheet>
<TitlePicker open={picking} title="Add a favorite" onpick={(p) => { picking = false; if (me && !me.favorites.some((f) => f.itemId === p.id)) void favorites([...me.favorites.map((f) => f.itemId), p.id]); }} onclose={() => (picking = false)} />

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 0; }
  .top .btn { margin-left: -12px; padding: 0 12px; }
  .page { max-width: 1500px; padding: 0 var(--gutter) 30px; }
  h1 { margin: 6px 0 16px; font-size: 30px; font-weight: 800; letter-spacing: -0.02em; }
  .cols { display: grid; grid-template-columns: minmax(0, 1fr); gap: 24px; }
  aside { display: grid; gap: 12px; align-content: start; }
  aside h3 { margin: 0 4px; font-size: 15px; }
  @media (min-width: 1040px) { .cols { grid-template-columns: minmax(0, 1fr) clamp(360px, 32%, 460px); } aside { position: sticky; top: 20px; align-self: start; } }
  .pics > *, .favs, .lab { width: 100%; }
  .pic { display: flex; align-items: center; gap: 18px; }
  .col { display: grid; gap: 8px; }
  .btns { display: flex; flex-wrap: wrap; gap: 8px; }
  .colors { display: flex; flex-wrap: wrap; gap: 12px; padding: 4px; }
  .dot { width: 34px; height: 34px; border-radius: 50%; background: var(--c); transition: transform 0.2s var(--ease), box-shadow 0.2s; }
  .dot.on { box-shadow: 0 0 0 3px var(--panel), 0 0 0 5px var(--c); transform: scale(1.06); }
  .ban, .pban { position: relative; display: block; width: 100%; aspect-ratio: 4; overflow: hidden; background: radial-gradient(120% 160% at 18% 0, color-mix(in srgb, var(--c) 62%, transparent), transparent 62%), radial-gradient(90% 150% at 92% 100%, color-mix(in srgb, var(--accent) 48%, transparent), transparent 60%), var(--panel-hi); }
  .ban { border-radius: var(--radius); }
  .ban img, .pban img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  .ban span { position: absolute; right: 10px; bottom: 10px; display: flex; align-items: center; gap: 8px; min-height: 36px; padding: 0 12px; border-radius: 8px; background: rgba(0, 0, 0, 0.66); color: #fff; font-size: 14px; font-weight: 600; }
  .lab { display: flex; justify-content: space-between; }
  .num { font-variant-numeric: tabular-nums; }
  .favs { display: grid; grid-template-columns: repeat(4, minmax(0, 120px)); gap: 12px; }
  .fav { position: relative; }
  .art { display: grid; place-items: center; aspect-ratio: 2 / 3; border-radius: 9px; overflow: hidden; background: var(--panel-hi); font-size: 13px; font-weight: 600; text-align: center; }
  .add { border: 2px dashed var(--line); background: none; color: var(--dim); }
  .off { position: absolute; top: -8px; right: -8px; display: grid; place-items: center; width: 40px; height: 40px; color: #fff; }
  .off::before { content: ''; position: absolute; inset: 6px; border-radius: 50%; background: rgba(0, 0, 0, 0.78); }
  .off > :global(svg) { position: relative; }
  .card { border-radius: var(--radius-lg); overflow: hidden; }
  .pin { display: grid; justify-items: start; gap: 4px; padding: 0 18px 18px; }
  .face { position: relative; margin-top: -38px; display: grid; border-radius: 22.8px; box-shadow: 0 0 0 5px var(--panel); background: var(--panel); }
  .nm { margin-top: 6px; font-size: 21px; font-weight: 800; }
  .sub { display: flex; gap: 10px; font-size: 14px; }
  .pv { display: inline-flex; align-items: center; gap: 5px; }
  .pin p { margin: 6px 0 0; font-size: 15px; line-height: 1.45; overflow-wrap: anywhere; }
  .shut { display: flex; align-items: center; gap: 10px; margin-top: 12px; font-size: 14px; }
  .pf { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; width: 100%; margin-top: 12px; }
  .sheet { display: grid; gap: 12px; }
  h4 { margin: 4px 4px 0; font-size: 13px; font-weight: 600; }
  .thumbs { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 10px; }
  .thumbs img { display: block; width: 100%; aspect-ratio: 16 / 9; object-fit: cover; border-radius: 8px; }
  .thumbs button { transition: transform 0.15s; }
  .thumbs button:active { transform: scale(0.97); }
</style>
