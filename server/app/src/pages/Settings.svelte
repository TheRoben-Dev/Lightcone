<script lang="ts">
  // Settings live on the server, so every paired device shares them (theme included; it's the
  // same Lightcone everywhere).
  import { appear, fold } from '../lib/motion';
  import { api, get, post, del, type UpdateInfo } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { capped, qualities, upTo } from '../lib/quality';
  import { themes, swatchesFor, findTheme, withSwatch } from '../lib/themes';
  import Toggle from '../components/Toggle.svelte';
  import Choice from '../components/Choice.svelte';
  import Icon from '../components/Icon.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import HomeLayout from '../components/HomeLayout.svelte';
  import LightsSetup from '../components/LightsSetup.svelte';
  import AccountPane from '../components/panes/AccountPane.svelte';
  import PeoplePane from '../components/panes/PeoplePane.svelte';
  import LibrariesPane from '../components/panes/LibrariesPane.svelte';
  import CollectionsPane from '../components/panes/CollectionsPane.svelte';
  import CheckUpPane from '../components/panes/CheckUpPane.svelte';
  import IntrosPane from '../components/panes/IntrosPane.svelte';
  import SpacePane from '../components/panes/SpacePane.svelte';
  import StoragePane from '../components/panes/StoragePane.svelte';
  import FilesPane from '../components/panes/FilesPane.svelte';
  import ServerPane from '../components/panes/ServerPane.svelte';
  import TasksPane from '../components/panes/TasksPane.svelte';
  import LogsPane from '../components/panes/LogsPane.svelte';
  import HttpsHelp from '../components/HttpsHelp.svelte';
  import TmdbCredit from '../components/TmdbCredit.svelte';
  import ClipsPane from '../components/panes/ClipsPane.svelte';
  import TvAppPane from '../components/panes/TvAppPane.svelte';
  import { updates } from '../lib/updates.svelte';
  import { tv } from '../lib/tv';
  import { clock, locale } from '../lib/i18n.svelte';

  let { pane = '' }: { pane?: string } = $props();
  // Your own settings first; the server's (owner and admins) in their own group below.
  const panes = $derived([
    { id: 'account', label: 'Account', icon: 'user' },
    { id: 'appearance', label: 'Appearance', icon: 'sparkle' },
    { id: 'playback', label: 'Playback', icon: 'play' },
    { id: 'cinema', label: 'Cinema', icon: 'ticket' },
    { id: 'library', label: 'Library', icon: 'film' },
    { id: 'sources', label: 'Other servers', icon: 'collection' },
    { id: 'devices', label: 'Devices', icon: 'devices' },
    ...(app.isAdmin || app.clips ? [{ id: 'clips', label: 'Game clips', icon: 'gamepad' }] : []),
    ...(app.isAdmin
      ? [
          { id: 'server', label: 'Server', icon: 'server', admin: true },
          { id: 'libraries', label: 'Libraries', icon: 'folder', admin: true },
          { id: 'collections', label: 'Collections', icon: 'collection', admin: true },
          { id: 'storage', label: 'Storage', icon: 'disk', admin: true },
          { id: 'files', label: 'Files', icon: 'list', admin: true },
          { id: 'space', label: 'Free up space', icon: 'shrink', admin: true },
          { id: 'checkup', label: 'Library check-up', icon: 'checkup', admin: true },
          { id: 'intros', label: 'Intros and credits', icon: 'skip-fwd', admin: true },
          { id: 'tasks', label: 'Background tasks', icon: 'clock', admin: true },
          { id: 'people', label: 'People', icon: 'people', admin: true },
          { id: 'logs', label: 'Logs', icon: 'log', admin: true },
          { id: 'updates', label: 'Updates', icon: 'update', admin: true },
        ]
      : []),
    ...(tv.on ? [{ id: 'tv', label: 'TV app', icon: 'tv' }] : []),
    { id: 'about', label: 'About', icon: 'info' },
  ] as { id: string; label: string; icon: string; admin?: boolean }[]);
  const active = $derived(pane || (app.size === 'regular' ? 'account' : ''));
  const s = $derived(app.settings);

  function open(id: string) {
    app.navigate(`/settings/${id}`, app.size === 'regular');
  }

  // ---- servers ----
  let srv = $state<Awaited<ReturnType<typeof api.state>> | null>(null);
  let plexPin = $state<{ id: number; code: string } | null>(null);
  let plexStatus = $state('');
  let jfUrl = $state('');
  let jfUser = $state('');
  let jfPass = $state('');
  let jfFound = $state<{ url: string; name: string; quickConnect: boolean } | null>(null);
  let jfCode = $state('');
  let busy = $state(false);

  async function loadState() {
    srv = await api.state();
  }
  $effect(() => {
    if (active === 'sources' || active === 'about') loadState();
  });

  async function plexSignIn() {
    busy = true;
    try {
      const pin = await post<{ id: number; code: string; url: string }>('/api/plex/pin');
      plexPin = pin;
      plexStatus = 'waiting';
      const poll = async () => {
        if (!plexPin) return;
        const st = await get<{ status: string; servers: { machineId: string; name: string }[] }>(`/api/plex/pin/${pin.id}`);
        plexStatus = st.status;
        if (st.status === 'waiting' || st.status === 'linked') setTimeout(poll, 2000);
        if (st.status === 'done') {
          app.notify('Plex is connected. Loading your library…', 'good');
          plexPin = null;
          loadState();
          app.dirty++;
        }
        if (st.status === 'linked' && st.servers.length > 1) {
          await post('/api/plex/servers', { ids: st.servers.map((x) => x.machineId) });
          plexPin = null;
          loadState();
          app.dirty++;
        }
      };
      setTimeout(poll, 2000);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function removeSource(id: string, name: string) {
    if (!confirm(`Remove ${name} from Lightcone?`)) return;
    await del(`/api/sources?id=${encodeURIComponent(id)}`);
    loadState();
    app.dirty++;
  }
  async function plexSignOut() {
    if (!confirm('Sign out of Plex on this server? Every device loses the Plex library.')) return;
    await post('/api/plex/signout');
    loadState();
    app.dirty++;
  }
  async function jfFind() {
    busy = true;
    try {
      jfFound = await post('/api/jellyfin/find', { url: jfUrl });
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function jfLogin() {
    busy = true;
    try {
      await post('/api/jellyfin/login', { url: jfFound!.url, user: jfUser, password: jfPass });
      app.notify(`Connected to ${jfFound!.name}`, 'good');
      jfFound = null;
      jfPass = '';
      loadState();
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function jfQuick() {
    const r = await post<{ id: string; code: string }>('/api/jellyfin/quickconnect', { url: jfFound!.url });
    jfCode = r.code;
    const poll = async () => {
      const st = await get<{ status: string }>(`/api/jellyfin/quickconnect/${r.id}`);
      if (st.status === 'waiting') setTimeout(poll, 2000);
      else {
        jfCode = '';
        if (st.status === 'done') {
          app.notify(`Connected to ${jfFound!.name}`, 'good');
          jfFound = null;
          loadState();
          app.dirty++;
        } else app.notify('The Quick Connect code expired.', 'error');
      }
    };
    setTimeout(poll, 2000);
  }

  // ---- devices ----
  let devices = $state<Awaited<ReturnType<typeof api.devices>>>([]);
  let newCode = $state('');
  $effect(() => {
    if (active === 'devices') api.devices().then((d) => (devices = d));
  });
  async function makeCode() {
    newCode = (await api.pairCode()).code;
  }
  async function revoke(id: string, name: string, current: boolean) {
    if (!confirm(current ? 'Unpair this device? You’ll have to sign in again to use it.' : `Unpair ${name}?`)) return;
    await del(`/api/devices/${id}`);
    if (current) location.reload();
    devices = await api.devices();
  }

  // ---- updates ----
  const upd = $derived<UpdateInfo | null>(updates.info);
  let updating = $state(false);
  $effect(() => {
    if (active === 'updates') void updates.refresh();
  });
  async function checkNow() {
    const now = (updates.info = await api.update(true));
    if (!now.available && !now.error) app.notify('Lightcone Server is up to date.', 'good');
  }
  async function install() {
    updating = true;
    try {
      await api.applyUpdate();
      app.notify('Installing… the app reloads when the server is back.', 'good');
      const wait = async () => {
        try {
          const h = await api.hello();
          if (h.version !== upd?.current) location.reload();
          else setTimeout(wait, 1500);
        } catch {
          setTimeout(wait, 1500);
        }
      };
      setTimeout(wait, 4000);
    } catch (e) {
      updating = false;
      app.notify((e as Error).message, 'error');
    }
  }

  const seekOptions = [5, 10, 15, 20, 30, 45, 60].map((v) => ({ value: v, label: `${v} seconds` }));
  const most = $derived(app.account?.maxQuality);
  const qualityOptions = $derived(upTo(qualities.map((q) => (q.value === 'original' ? { ...q, label: 'Original (direct play)' } : q)), most));
  const langOptions = [
    { value: '', label: 'Off' },
    { value: 'en', label: 'English' },
    { value: 'sv', label: 'Swedish' },
    { value: 'da', label: 'Danish' },
    { value: 'no', label: 'Norwegian' },
    { value: 'fi', label: 'Finnish' },
    { value: 'de', label: 'German' },
    { value: 'fr', label: 'French' },
    { value: 'es', label: 'Spanish' },
    { value: 'ja', label: 'Japanese' },
  ];
</script>

{#if app.size !== 'regular' && active}
  <div in:appear class="back">
    <button class="btn ghost" onclick={() => { app.back('/settings'); }}><Icon name="back" />Settings</button>
  </div>
{:else}
  <PageHeader title="Settings" />
{/if}

<div class="wrap" class:split={app.size === 'regular'}>
  {#if app.size === 'regular' || !active}
    <nav transition:fold class="list panel">
      {#each panes as p, i}
        {#if p.admin && !panes[i - 1]?.admin}<span transition:fold class="sect label dim">This server</span>{/if}
        <button class="item" class:on={active === p.id} onclick={() => open(p.id)}>
          <span class="ico"><Icon name={p.icon} size={19} /></span>
          <span class="label">{p.label}</span>
          {#if p.id === 'updates' && updates.ready}<span in:appear class="tag">Update ready</span>{/if}
          {#if app.size !== 'regular'}<span transition:fold class="chev dim"><Icon name="forward" size={16} /></span>{/if}
        </button>
      {/each}
    </nav>
  {/if}

  {#if active && s}
    {#key active}
      <section in:appear class="pane">
        {#if app.size !== 'regular'}<h1 transition:fold class="label">{panes.find((p) => p.id === active)?.label}</h1>{/if}

        {#if active === 'account'}
          <AccountPane />
        {:else if active === 'clips'}
          <ClipsPane />
        {:else if active === 'server' && app.isAdmin}
          <ServerPane />
        {:else if active === 'libraries' && app.isAdmin}
          <LibrariesPane />
        {:else if active === 'collections' && app.isAdmin}
          <CollectionsPane />
        {:else if active === 'storage' && app.isAdmin}
          <StoragePane />
        {:else if active === 'files' && app.isAdmin}
          <FilesPane />
        {:else if active === 'space' && app.isAdmin}
          <SpacePane />
        {:else if active === 'checkup' && app.isAdmin}
          <CheckUpPane />
        {:else if active === 'intros' && app.isAdmin}
          <IntrosPane />
        {:else if active === 'tasks' && app.isAdmin}
          <TasksPane />
        {:else if active === 'logs' && app.isAdmin}
          <LogsPane />
        {:else if active === 'people' && app.isAdmin}
          <PeoplePane />
        {:else if active === 'appearance'}
          <h3 in:appear class="label dim">Theme</h3>
          <div in:appear class="themes">
            {#each themes as t}
              {@const look = withSwatch(t, s.accents?.[t.id])}
              <button
                class="theme"
                class:on={s.theme === t.id}
                style="--tb: {look.bg}; --tp: {look.panel}; --ta: {look.accent}; --tt: {look.text}; --tl: {look.line}; --tr: {Math.min(t.radius, 12)}px"
                onclick={() => { app.save({ theme: t.id }); }}
              >
                <span class="sw">
                  <span class="bar"></span>
                  <span class="tiles"><i></i><i></i><i></i></span>
                </span>
                <span class="tn">{t.label}</span>
              </button>
            {/each}
          </div>
          <p in:appear class="dim blurb">{findTheme(s.theme).blurb}</p>
          <h3 in:appear class="label dim">{s.theme === 'pocket' ? 'Screen' : 'Accent colour'}</h3>
          <div in:appear class="swatches">
            <button class="swatch" class:on={!s.accents?.[s.theme]} style="--c: {findTheme(s.theme).accent}" onclick={() => { const a = { ...s.accents }; delete a[s.theme]; app.save({ accents: a }); }} aria-label="Theme default"></button>
            {#each swatchesFor(findTheme(s.theme)) as sw}
              <button class="swatch" class:on={s.accents?.[s.theme] === sw.id} style="--c: {sw.color}" onclick={() => app.save({ accents: { ...s.accents, [s.theme]: sw.id } })} aria-label={sw.label}></button>
            {/each}
          </div>
          <div in:appear class="group panel">
            <Toggle label="Animated background" hint="The theme’s slow backdrop behind the menus." checked={s.animatedBackground} onchange={(v) => app.save({ animatedBackground: v })} />
            <Choice label="Poster size" value={s.posterSize ?? 100} options={[{ value: 80, label: 'Small' }, { value: 100, label: 'Normal' }, { value: 125, label: 'Large' }, { value: 150, label: 'Extra large' }]} onchange={(v) => app.save({ posterSize: v })} />
            <Choice label="CRT screen" value={s.crt ? (s.crtLevel ?? 2) : 0} options={[{ value: 0, label: 'Off' }, { value: 1, label: 'Subtle' }, { value: 2, label: 'Medium' }, { value: 3, label: 'Strong' }]} onchange={(v) => app.save(v ? { crt: true, crtLevel: v } : { crt: false })} hint="Scanlines and a curved-glass shade over the menus. Films stay clean." />
            <Toggle label="Reduce motion" hint="Turns off transitions and animations." checked={s.reduceMotion} onchange={(v) => app.save({ reduceMotion: v })} />
          </div>
        {:else if active === 'playback'}
          <div in:appear class="group panel">
            <Choice label="Skip back" value={s.seekBack} options={seekOptions} onchange={(v) => app.save({ seekBack: v })} hint="Double-tap the left side of the picture." />
            <Choice label="Skip forward" value={s.seekForward} options={seekOptions} onchange={(v) => app.save({ seekForward: v })} hint="Double-tap the right side." />
            <Toggle label="Projector intro" hint="The lamp strikes and the film goes up on the screen while it loads." checked={s.projectorIntro !== false} onchange={(v) => app.save({ projectorIntro: v })} />
            <Toggle label="Skip intros automatically" checked={s.autoSkipIntro} onchange={(v) => app.save({ autoSkipIntro: v })} />
            <Choice label="Up next countdown" value={s.upNextSeconds} options={[0, 5, 10, 15, 20, 30].map((v) => ({ value: v, label: v ? `${v} seconds` : 'Off' }))} onchange={(v) => app.save({ upNextSeconds: v })} />
            <Choice label="Still watching?" value={s.stillWatchingAfter ?? 3} options={[{ value: 0, label: 'Never ask' }, { value: 2, label: 'After 2 episodes' }, { value: 3, label: 'After 3 episodes' }, { value: 5, label: 'After 5 episodes' }]} onchange={(v) => app.save({ stillWatchingAfter: v })} hint="Asks when episodes have run on by themselves for a while." />
            <Choice label="Recap after a break" value={s.recapAfterDays ?? 7} options={[{ value: -1, label: 'Off' }, { value: 3, label: 'After 3 days' }, { value: 7, label: 'After a week' }, { value: 14, label: 'After 2 weeks' }, { value: 30, label: 'After a month' }]} onchange={(v) => app.save({ recapAfterDays: v })} hint="“Previously”: what happened last, before the next episode of a show you left for a while." />
            <Toggle label="Smart resume" hint="Starts a few seconds early to catch the last line again." checked={s.smartResume} onchange={(v) => app.save({ smartResume: v })} />
            <Toggle label="Hide spoilers" hint="No thumbnails or summaries for unwatched episodes." checked={s.hideSpoilers} onchange={(v) => app.save({ hideSpoilers: v })} />
          </div>
          <div in:appear class="group panel">
            <Choice label="Subtitles" value={s.subtitleLanguages?.[0] ?? ''} options={langOptions} onchange={(v) => app.save({ subtitleLanguages: v ? [v] : [] })} />
            <Choice label="Audio language" value={s.audioLanguages?.[0] ?? 'en'} options={langOptions.slice(1)} onchange={(v) => app.save({ audioLanguages: [v] })} />
            <Toggle label="Night mode" hint="Loud scenes come down and quiet dialogue comes up, for late nights and thin walls." checked={!!s.nightMode} onchange={(v) => app.save({ nightMode: v })} />
            <Toggle label="Clear voices" hint="Lifts the dialogue: the centre channel on surround tracks, speech frequencies on stereo." checked={!!s.clearVoices} onchange={(v) => app.save({ clearVoices: v })} />
            <Choice label="Media volume" value={s.mediaGainDb ?? 0} options={[-12, -9, -6, -3, 0, 3, 6, 9, 12].map((v) => ({ value: v, label: v === 0 ? '0 dB, as mixed' : v > 0 ? `+${v} dB` : `−${-v} dB` }))} onchange={(v) => app.save({ mediaGainDb: v })} hint="For quiet or loud mixes, on top of the device volume." />
            <Choice label="Subtitle size" value={s.subtitleScale} options={[75, 90, 100, 115, 130, 150].map((v) => ({ value: v, label: `${v}%` }))} onchange={(v) => app.save({ subtitleScale: v })} />
            <Choice label="Subtitle colour" value={s.subtitleColor ?? 'white'} options={[{ value: 'white', label: 'White' }, { value: 'yellow', label: 'Yellow' }, { value: 'cyan', label: 'Cyan' }, { value: 'green', label: 'Green' }]} onchange={(v) => app.save({ subtitleColor: v })} />
            <Choice label="Subtitle style" value={s.subtitleStyle ?? 'outline'} options={[{ value: 'outline', label: 'Outline' }, { value: 'shadow', label: 'Drop shadow' }, { value: 'box', label: 'Dark box' }]} onchange={(v) => app.save({ subtitleStyle: v })} />
            <Choice label="Subtitle height" value={s.subtitlePosition ?? 100} options={[{ value: 100, label: 'Bottom' }, { value: 95, label: 'A little higher' }, { value: 90, label: 'Higher' }, { value: 80, label: 'Much higher' }]} onchange={(v) => app.save({ subtitlePosition: v })} />
            <Toggle label="Bold subtitles" checked={!!s.subtitleBold} onchange={(v) => app.save({ subtitleBold: v })} />
          </div>
          <div in:appear class="group panel">
            <Choice label="Quality at home" value={capped(s.quality, most)} options={qualityOptions} onchange={(v) => app.save({ quality: v })} hint="Original plays the file as it is, or repackages it without re-encoding." />
            <Choice label="Quality away from home" value={capped(s.qualityAway, most)} options={qualityOptions} onchange={(v) => app.save({ qualityAway: v })} hint="When the media server is reached from outside your network." />
          </div>
        {:else if active === 'cinema'}
          <h3 in:appear class="label dim">The show</h3>
          <div in:appear class="group panel">
            <Choice label="Pre-show" value={s.preShowTrailers ?? 0} options={[{ value: 0, label: 'Off' }, { value: 1, label: '1 trailer' }, { value: 2, label: '2 trailers' }, { value: 3, label: '3 trailers' }]} onchange={(v) => app.save({ preShowTrailers: v })} hint="Before a movie that starts from the top: trailers of films in your library you haven’t seen, same genre first." />
            <Toggle label="Lights down" hint="The picture and the room ease into darkness as a film starts." checked={s.lightsDown !== false} onchange={(v) => app.save({ lightsDown: v })} />
            <Choice label="Fade time" value={s.lightsDownSeconds ?? 4} options={[2, 4, 6, 10].map((v) => ({ value: v, label: `${v} seconds` }))} onchange={(v) => app.save({ lightsDownSeconds: v })} />
          </div>
          <h3 in:appear class="label dim">Room lights</h3>
          <div in:appear class="group panel">
            <Toggle label="Room lights" hint="Linked smart lights dim with Lights down. The server runs them, so it works from every device." checked={s.roomLights !== false} onchange={(v) => app.save({ roomLights: v })} />
            <Choice label="Dim lights to" value={s.roomDimLevel ?? 10} options={[0, 5, 10, 20, 35].map((v) => ({ value: v, label: v ? `${v} %` : 'Off' }))} onchange={(v) => app.save({ roomDimLevel: v })} />
            <Toggle label="For episodes too" hint="Not just movies." checked={!!s.roomLightsEpisodes} onchange={(v) => app.save({ roomLightsEpisodes: v })} />
            <Toggle label="Lights up over the credits" checked={s.creditsLightsUp !== false} onchange={(v) => app.save({ creditsLightsUp: v })} />
            <Toggle label="Post-credits hint" hint="“Stay seated” when there’s a scene after the credits." checked={s.postCreditsHint !== false} onchange={(v) => app.save({ postCreditsHint: v })} />
          </div>
          <LightsSetup />
          <h3 in:appear class="label dim">After the film</h3>
          <div in:appear class="group panel">
            <Toggle label="Ticket stubs" hint="Every movie you finish or mark watched leaves a stub in your Scrapbook." checked={s.ticketStubs !== false} onchange={(v) => app.save({ ticketStubs: v })} />
            <Toggle label="Review card" hint="Rate a movie or a show when you finish it or mark it watched; the rating goes to Plex or Jellyfin too." checked={s.reviewCard !== false} onchange={(v) => app.save({ reviewCard: v })} />
            <button class="linkrow" onclick={() => app.navigate('/scrapbook')}><span>Open the Scrapbook</span><Icon name="forward" size={16} /></button>
          </div>
          <h3 in:appear class="label dim">Programming</h3>
          <div in:appear class="group panel">
            <Toggle label="Usher’s pick" hint="One film on Home that ends before the time you choose there." checked={s.usherPick !== false} onchange={(v) => app.save({ usherPick: v })} />
            <Toggle label="Festival nights" hint="Themed programmes from your library, three films each, new every week." checked={s.festivals !== false} onchange={(v) => { app.save({ festivals: v }); app.dirty++; }} />
          </div>
          <h3 in:appear class="label dim">Atmosphere</h3>
          <div in:appear class="group panel">
            <Choice label="Film grain" value={s.filmGrain ?? 'off'} options={[{ value: 'off', label: 'Off' }, { value: 'subtle', label: 'Subtle' }, { value: 'film', label: 'Film' }]} onchange={(v) => app.save({ filmGrain: v })} hint="A fine, moving grain over the picture, like a print." />
            <Choice label="Scope matte" value={s.scopeMatte ?? 'black'} options={[{ value: 'black', label: 'Black bars' }, { value: 'curtain', label: 'Velvet curtain' }, { value: 'vignette', label: 'Soft vignette' }]} onchange={(v) => app.save({ scopeMatte: v })} hint="What fills the bars above and below wide films." />
            <Choice label="Projector volume" value={s.soundVolume} options={[{ value: 0, label: 'Off' }, { value: 25, label: 'Quiet' }, { value: 50, label: 'Medium' }, { value: 75, label: 'Loud' }, { value: 100, label: 'Full' }]} onchange={(v) => app.save({ soundVolume: v })} hint="The projector starting up before a film, and its hum." />
            <Toggle label="Projector hum" hint="A soft hum in the menus and while paused." checked={!!s.projectorHum} onchange={(v) => app.save({ projectorHum: v })} />
          </div>
        {:else if active === 'library'}
          <h3 in:appear class="label dim">Home rows</h3>
          <HomeLayout />
          <h3 in:appear class="label dim">Library</h3>
          <div in:appear class="group panel">
            <Toggle label="Automatic collections" hint="By franchise, director, genre and decade." checked={s.autoCollections} onchange={(v) => app.save({ autoCollections: v })} />
            <Toggle label="Did you know?" hint="A behind-the-scenes fact on movie and show pages (from Wikipedia)." checked={s.trivia} onchange={(v) => app.save({ trivia: v })} />
            <Toggle label="Sample library" hint="Made-up titles to try Lightcone without a server." checked={s.demoLibrary} onchange={(v) => { app.save({ demoLibrary: v }); app.dirty++; }} />
          </div>
        {:else if active === 'sources'}
          <h3 in:appear class="label dim">Connected</h3>
          <div in:appear class="group panel">
            {#each srv?.sources.filter((x) => x.type !== 'Demo' && x.name !== 'Lightcone Server') ?? [] as src}
              <div class="srow">
                <span class="ico"><Icon name="server" size={19} /></span>
                <span class="stext"><span>{src.name}</span><span class="dim small">{src.type} · {src.items} items · {src.status}</span></span>
                <button class="btn ghost small" onclick={() => removeSource(src.id, src.name)}>Remove</button>
              </div>
            {:else}
              <p in:appear class="dim pad">Only this server’s library. You can add a Plex or another Jellyfin server alongside it.</p>
            {/each}
          </div>

          <h3 in:appear class="label dim">Plex</h3>
          <div in:appear class="group panel padded">
            {#if srv?.plex.signedIn}
              <p in:appear>Signed in as <b translate="no">{srv.plex.name}</b>.</p>
              <button in:appear class="btn" onclick={plexSignOut}>Sign out of Plex</button>
            {:else if plexPin}
              <p in:appear>Go to <b>plex.tv/link</b> on any device and enter:</p>
              <div in:appear class="bigcode">{plexPin.code}</div>
              <a in:appear class="btn primary" href="https://plex.tv/link" target="_blank" rel="noopener">Open plex.tv/link</a>
              <p in:appear class="dim small">{plexStatus === 'waiting' ? 'Waiting for the code…' : plexStatus === 'linked' ? 'Linked. Loading servers…' : plexStatus === 'expired' ? 'The code expired. Try again.' : ''}</p>
            {:else}
              <p in:appear class="dim">Your own Plex library next to this server’s, for your account only. Signs in on the server; your devices never see the Plex token.</p>
              <button in:appear class="btn primary" disabled={busy} onclick={plexSignIn}>Sign in with Plex</button>
            {/if}
          </div>

          <h3 in:appear class="label dim">Jellyfin</h3>
          <div in:appear class="group panel padded">
            {#if !jfFound}
              <input in:appear class="input" placeholder="Server address, e.g. 192.168.0.10:8096" bind:value={jfUrl} autocapitalize="off" autocomplete="off" spellcheck="false" />
              <button in:appear class="btn" disabled={busy || !jfUrl} onclick={jfFind}>Find server</button>
            {:else}
              <p in:appear>Found <b translate="no">{jfFound.name}</b>.</p>
              {#if jfCode}
                <p in:appear>Enter this code in Jellyfin under Quick Connect:</p>
                <div in:appear class="bigcode">{jfCode}</div>
              {:else}
                <input in:appear class="input" placeholder="User name" bind:value={jfUser} autocapitalize="off" autocomplete="username" />
                <input in:appear class="input" type="password" placeholder="Password" bind:value={jfPass} autocomplete="current-password" />
                <div in:appear class="btns">
                  <button class="btn primary" disabled={busy || !jfUser} onclick={jfLogin}>Sign in</button>
                  {#if jfFound.quickConnect}<button transition:fold class="btn" onclick={jfQuick}>Use Quick Connect</button>{/if}
                  <button class="btn ghost" onclick={() => (jfFound = null)}>Cancel</button>
                </div>
              {/if}
            {/if}
          </div>
        {:else if active === 'devices'}
          <div in:appear class="group panel padded app">
            <p><b>Using a TV PC or a handheld?</b> The Lightcone app is made for a controller: Steam Deck, ROG Ally, or a PC connected to the TV. On anything with touch, or a mouse and keyboard, stay on this site.</p>
            <p class="dim">In the app: Sources › Lightcone Server, enter this server’s address and a code from below.</p>
            <a class="btn" href="https://github.com/TheRoben-Dev/Lightcone/releases" target="_blank" rel="noopener">Get the Lightcone app</a>
          </div>
          <div in:appear class="group panel">
            {#each devices as d}
              <div class="srow">
                <span class="ico"><Icon name={d.kind === 'app' ? 'tv' : 'devices'} size={19} /></span>
                <span class="stext"><span translate="no">{d.name}{#if d.current} <span transition:fold class="tag">This device</span>{/if}</span><span class="dim small">{d.kind === 'app' ? 'Lightcone app' : 'Browser'}{d.account ? ` · ${d.account}` : ' · Who’s watching'} · last seen {new Date(d.lastSeen).toLocaleDateString(locale())}</span></span>
                <button class="btn ghost small" onclick={() => revoke(d.id, d.name, d.current)}>Unpair</button>
              </div>
            {/each}
          </div>
          <div in:appear class="group panel padded">
            <p class="dim">Signing in on a TV or in the Lightcone app? Make a code here and type it there. It signs that device in as you, so don’t give it to others.</p>
            {#if newCode}<div transition:fold class="bigcode">{newCode}</div><p transition:fold class="dim small">Valid for 15 minutes.</p>{/if}
            <button class="btn primary" onclick={makeCode}>Make a code</button>
          </div>
        {:else if active === 'updates'}
          <div in:appear class="group panel padded">
            {#if upd}
              <p transition:fold>Lightcone Server <b>{upd.current}</b>{upd.available && upd.latest ? `, ${upd.latest.version} is out` : upd.latest && !upd.error ? ', up to date' : ''}.</p>
              {#if upd.available && upd.latest?.notes}<pre transition:fold class="notes">{upd.latest.notes}</pre>{/if}
              <div transition:fold class="btns">
                {#if upd.available && upd.canSelfUpdate}
                  <button transition:fold class="btn primary" disabled={updating} onclick={install}>{updating ? 'Installing…' : `Install ${upd.latest?.version}`}</button>
                {/if}
                <button class="btn" onclick={checkNow}>Check now</button>
              </div>
              {#if upd.available && !upd.canSelfUpdate}
                <p transition:fold class="dim small">Run <code>sudo lightcone-server update</code> on the server.</p>
              {/if}
              {#if upd.error}<p transition:fold class="dim small">Last check failed: <span>{upd.error}</span>{#if upd.retryAt} <span>{`Try again after ${clock(new Date(upd.retryAt))}.`}</span>{/if}</p>{/if}
            {/if}
          </div>
          {#if app.web}
            <div transition:fold class="group panel">
              <Toggle label="Install updates automatically" hint="At night, when nothing is playing." checked={app.web.autoUpdate} onchange={(v) => app.saveWeb({ autoUpdate: v })} />
              <Choice label="Update channel" value={app.web.channel} options={[{ value: 'stable', label: 'Stable' }, { value: 'test', label: 'Test builds' }]} onchange={(v) => app.saveWeb({ channel: v })} />
            </div>
          {/if}
        {:else if active === 'tv'}
          <TvAppPane />
        {:else if active === 'about'}
          <div in:appear class="group panel padded">
            <p><b>Lightcone Server</b> {app.version}</p>
            <p class="dim">Your own cinema at home: the library runs on a built-in Jellyfin, and this site is Lightcone for phones, tablets, laptops and desktops. The app is for TV PCs and handhelds.</p>
            <p class="dim small">Away from home? Install Tailscale on the server and your devices. It gives you an https address that works everywhere, with nothing opened on your router.</p>
            {#if app.isAdmin}<HttpsHelp />{/if}
            {#if app.isAdmin}<div class="btns"><button class="btn" onclick={() => open('logs')}><Icon name="log" size={18} />Show the logs</button></div>{/if}
            <TmdbCredit />
            <p class="dim small">Which titles are anime comes from <a href="https://github.com/Anime-Lists/anime-lists" target="_blank" rel="noopener">Anime-Lists</a>. Story arcs and filler come from <a href="https://skipthefiller.com" target="_blank" rel="noopener">SkipTheFiller</a> (CC BY 4.0).</p>
          </div>
        {/if}
      </section>
    {/key}
  {/if}
</div>

<style>
  .back { padding: calc(8px + var(--safe-top)) 8px 0; }
  .wrap { padding: 0 var(--gutter) 40px; }
  .wrap.split {
    display: grid;
    grid-template-columns: 260px 1fr;
    gap: 22px;
    align-items: start;
  }
  .list { display: flex; flex-direction: column; padding: 6px; }
  .split .list { position: sticky; top: calc(16px + var(--safe-top)); }
  .item {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 50px;
    padding: 0 12px;
    border-radius: var(--radius);
    font-size: 16px;
    font-weight: 500;
    text-align: left;
    transition: background-color 0.2s;
  }
  .item.on { background: rgba(var(--accent-rgb), 0.18); color: var(--bright); }
  .item:active { background: var(--panel-hi); }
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
  .chev { margin-left: auto; display: flex; }
  .sect { display: block; padding: 14px 12px 6px; font-size: 12px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.08em; }
  .app p { font-size: 15px; }
  .pane { animation: rise 0.4s var(--ease) both; max-width: 760px; }
  .pane h1 { margin: 6px 0 16px; font-size: 30px; }
  h3 { margin: 22px 4px 10px; font-size: 13px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.08em; }
  h3:first-child, .pane h1 + h3 { margin-top: 4px; }
  .group { margin-bottom: 16px; overflow: hidden; }
  .group > :global(* + *) { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .group.padded { padding: 16px; display: flex; flex-direction: column; gap: 12px; align-items: flex-start; }
  .group.padded > :global(* + *) { border-top: 0; }
  .group.padded p { margin: 0; line-height: 1.45; }
  .pad { padding: 16px; margin: 0; }
  .themes {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(118px, 1fr));
    gap: 12px;
  }
  .theme { display: flex; flex-direction: column; gap: 8px; text-align: left; transition: transform 0.2s var(--ease); }
  .theme:active { transform: scale(0.96); }
  .sw {
    position: relative;
    aspect-ratio: 4/3;
    border-radius: var(--tr);
    background: var(--tb);
    border: 2px solid var(--tl);
    overflow: hidden;
    padding: 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
    transition: border-color 0.2s, box-shadow 0.25s;
  }
  .theme.on .sw { border-color: var(--ta); box-shadow: 0 0 0 3px color-mix(in srgb, var(--ta) 30%, transparent); }
  .bar { height: 8px; width: 55%; border-radius: 4px; background: var(--tt); opacity: 0.85; }
  .tiles { display: flex; gap: 6px; flex: 1; }
  .tiles i { flex: 1; border-radius: calc(var(--tr) * 0.5); background: var(--tp); }
  .tiles i:first-child { background: var(--ta); }
  .tn { font-size: 14px; font-weight: 600; }
  .blurb { margin: 12px 4px 0; font-size: 14px; }
  .swatches { display: flex; gap: 12px; flex-wrap: wrap; margin-bottom: 18px; }
  .swatch {
    width: 36px;
    height: 36px;
    border-radius: 50%;
    background: var(--c);
    box-shadow: inset 0 0 0 2px rgba(0, 0, 0, 0.2);
    transition: transform 0.2s var(--ease), box-shadow 0.2s;
  }
  .swatch.on { box-shadow: 0 0 0 3px var(--bg), 0 0 0 5px var(--c); transform: scale(1.06); }
  .linkrow { display: flex; align-items: center; justify-content: space-between; width: 100%; min-height: 56px; padding: 10px 16px; font-size: 16px; font-weight: 500; text-align: left; }
  .srow { display: flex; align-items: center; gap: 12px; min-height: 64px; padding: 8px 12px 8px 16px; }
  .stext { display: flex; flex-direction: column; gap: 2px; flex: 1; min-width: 0; }
  .small { font-size: 13px; }
  .btn.small { min-height: 36px; padding: 0 12px; font-size: 14px; }
  .bigcode {
    font-size: 38px;
    font-weight: 800;
    letter-spacing: 0.24em;
    font-variant-numeric: tabular-nums;
    color: var(--accent-text);
  }
  .btns { display: flex; gap: 10px; flex-wrap: wrap; }
  .tag { font-size: 11px; padding: 2px 8px; border-radius: 999px; background: rgba(var(--accent-rgb), 0.2); color: var(--accent-text); margin-left: 6px; }
  .notes {
    width: 100%;
    max-height: 320px;
    overflow: auto;
    font-size: 12px;
    background: var(--bg);
    padding: 12px;
    border-radius: var(--radius);
    white-space: pre-wrap;
    margin: 0;
  }
  code { font-family: ui-monospace, Menlo, monospace; font-size: 12.5px; background: var(--panel-hi); padding: 1px 6px; border-radius: 5px; color: var(--text); }
</style>
