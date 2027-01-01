<script lang="ts">
  import { onMount, untrack } from 'svelte';
  import { api, whenPassword, whenUnpaired, type Hello } from './lib/api';
  import { app } from './lib/store.svelte';
  import { dropCovers } from './lib/covers';
  import { forgetPages, warmTabs } from './lib/cache';
  import { edgeSwipe } from './lib/gestures';
  import { turnPage } from './lib/motion';
  import Background from './components/Background.svelte';
  import Nav from './components/Nav.svelte';
  import ItemMenu from './components/ItemMenu.svelte';
  import Toast from './components/Toast.svelte';
  import Welcome from './pages/Welcome.svelte';
  import Profiles from './pages/Profiles.svelte';
  import NewPassword from './pages/NewPassword.svelte';
  import AddMedia from './pages/AddMedia.svelte';
  import Home from './pages/Home.svelte';
  import Library from './pages/Library.svelte';
  import AnimePage from './pages/Anime.svelte';
  import Item from './pages/Item.svelte';
  import Search from './pages/Search.svelte';
  import Browse from './pages/Browse.svelte';
  import Person from './pages/Person.svelte';
  import TitlePanel from './components/TitlePanel.svelte';
  import NoticesPanel from './components/NoticesPanel.svelte';
  import PollMaker from './components/PollMaker.svelte';
  import { notices } from './lib/notices.svelte';
  import Watchlist from './pages/Watchlist.svelte';
  import Settings from './pages/Settings.svelte';
  import Clips from './pages/Clips.svelte';
  import ClipPage from './pages/Clip.svelte';
  import SocialPage from './pages/Social.svelte';
  import SocialPeople from './pages/SocialPeople.svelte';
  import EditPage from './pages/EditPage.svelte';
  import ReviewPage from './pages/ReviewPage.svelte';
  import Profile from './pages/Profile.svelte';
  import { social } from './lib/social.svelte';
  import { clipView } from './lib/clips.svelte';
  import Memories from './pages/Memories.svelte';
  import Tickets from './pages/Tickets.svelte';
  import CastPage from './pages/CastPage.svelte';
  import CollectSheet from './components/CollectSheet.svelte';
  import SeenSheet from './components/SeenSheet.svelte';
  import MemorySheet from './components/MemorySheet.svelte';
  import DownloadSheet from './components/DownloadSheet.svelte';
  import { awards } from './lib/awards.svelte';
  import ListPage from './pages/ListPage.svelte';
  import AwardSheet from './components/AwardSheet.svelte';
  import SendSheet from './components/SendSheet.svelte';
  import ReviewSheet from './components/ReviewSheet.svelte';
  import TvKeyboard from './components/TvKeyboard.svelte';
  import ShellUpdate from './components/ShellUpdate.svelte';
  import { tv, focus } from './lib/tv';
  import MiniPlayer from './components/MiniPlayer.svelte';
  import CastRemote from './components/CastRemote.svelte';
  import { gcast } from './lib/gcast.svelte';
  import Wordmark from './components/Wordmark.svelte';
  import NowPlaying from './components/NowPlaying.svelte';
  import { music } from './lib/music.svelte';
  // The player pulls in hls.js and the subtitle renderers: load it only when something plays.
  const loadPlayer = () => import('./pages/Player.svelte');

  let hello = $state<Hello | null>(null);
  /** From Who's watching to the front door, for someone who isn't on the list. */
  let door = $state<'login' | 'join' | null>(null);
  let failed = $state('');
  let main = $state<HTMLElement | null>(null);

  const r = $derived(app.here);
  const playing = $derived(app.route.name === 'play');
  $effect.pre(() => { app.full = tv.on; });
  // The old page moves out and the new one in, the way the menu goes: up and down beside a side menu,
  // sideways over a tab bar and for pages a level down. Settings moves only its own pane.
  const pageKey = $derived(r.name + (r.name === 'settings' && app.size === 'regular' ? '' : JSON.stringify(r.params)));
  let shown = '', shownName = '', arrive: (() => void) | null = null;
  const order = $derived(app.size === 'compact'
    ? ['home', 'movies', 'shows', 'social', 'search', 'anime', 'music', 'clips', 'watchlist', 'memories', 'add', 'settings']
    : ['search', 'home', 'movies', 'shows', 'anime', 'music', 'social', 'clips', 'watchlist', 'memories', 'add', 'settings']);
  $effect.pre(() => {
    const key = pageKey, name = r.name;
    untrack(() => {
      if (shown && shown !== key && main && !playing) {
        const a = order.indexOf(shownName), b = order.indexOf(name);
        const tabs = a >= 0 && b >= 0 && a !== b;
        const n = tabs ? Math.sign(b - a) : app.wentBack ? -1 : 1;
        arrive = turnPage(main, tabs && app.size !== 'compact' ? { x: 0, y: n } : { x: n, y: 0 });
      }
      shown = key;
      shownName = name;
    });
  });
  $effect(() => {
    void pageKey;
    arrive?.();
    arrive = null;
  });
  // Pages that are a level down from a tab get the edge swipe back.
  const canSwipe = $derived(app.titled || r.name === 'item' || r.name === 'tickets' || r.name === 'cast' || r.name === 'browse' || r.name === 'person' || r.name === 'clip' || r.name === 'u' || (r.name === 'social' && !!r.params.section) || (r.name === 'anime' && !!r.params.pick) || (r.name === 'settings' && !!r.params.pane && app.size === 'compact'));

  $effect(() => {
    app.playing = playing;
    if (playing) app.notices = false;
  });
  // A tapped notification can open /notifications or /requests: Home, with that side of the pop-up over it.
  $effect(() => {
    if ((app.route.name !== 'notifications' && app.route.name !== 'requests') || !hello?.account) return;
    if (app.route.name === 'requests') notices.tab = 'requests';
    // Once this page is drawn: a page can't be swapped in the middle of drawing one.
    queueMicrotask(() => {
      app.navigate('/', true);
      app.notices = true;
    });
  });

  // TV: put the focus ring on each new page (and on the first screen once the server answers).
  $effect(() => {
    void app.route;
    void hello;
    void app.switching;
    void failed;
    if (tv.on) focus.pageChanged();
  });

  async function boot() {
    failed = '';
    forgetPages();
    social.reset();
    notices.reset();
    awards.reset();
    clipView.all = null;
    try {
      hello = await api.hello();
      app.version = hello.version;
      app.account = hello.account ?? null;
      app.clips = !!hello.clips;
      app.switching = false;
      door = null;
      if (hello.paired && hello.account && !hello.account.needsPassword) {
        await app.loadSettings();
        if (!tv.on) warmTabs();
      }
    } catch (e) {
      failed = (e as Error).message || 'Can’t reach the Lightcone server.';
    }
  }

  /** Signed in. In place of someone else, the page loads again so nothing of theirs stays. */
  function entered() {
    if (hello?.account) location.href = '/';
    else void boot();
  }

  // "/" or Ctrl+K puts the cursor in the search field from anywhere, as on most sites.
  function onKey(e: KeyboardEvent) {
    const typing = (e.target as HTMLElement | null)?.closest?.('input, textarea, [contenteditable]');
    if (tv.on || typing || playing || !hello?.account || e.altKey) return;
    if ((e.key === '/' && !e.ctrlKey && !e.metaKey) || (e.key.toLowerCase() === 'k' && (e.ctrlKey || e.metaKey))) {
      e.preventDefault();
      app.navigate('/search');
      const field = document.querySelector<HTMLInputElement>('[data-search]');
      field?.focus({ preventScroll: true });
      field?.select();
    }
  }

  onMount(() => {
    whenUnpaired((why) => {
      if (!hello) return;
      forgetPages();
      hello = why === 'no-account' ? { ...hello, account: null } : { ...hello, paired: false, account: null };
      app.account = null;
    });
    whenPassword(() => { if (hello?.account && !hello.account.needsPassword) void boot(); });
    boot();
    const off = edgeSwipe(() => document.querySelector<HTMLElement>('[data-title]') ?? main, () => app.back(), () => canSwipe);
    return off;
  });
</script>

<svelte:window onkeydown={onKey} />

{#snippet broken(e: unknown)}
  <!-- A page that can't be drawn says so, with a way back, instead of loading forever. -->
  <div class="broken">
    <p>This page couldn’t be shown.</p>
    <p class="dim small" translate="no">{e instanceof Error ? e.message : String(e)}</p>
    <button class="btn" onclick={() => app.back()}>Back</button>
  </div>
{/snippet}

{#if hello?.account && app.settings}
  {#key app.theme.id}
    <Background theme={app.theme} animate={app.settings.animatedBackground && !app.settings.reduceMotion} paused={playing} />
  {/key}
{:else}
  <Background theme={app.theme} animate={true} />
{/if}

{#if failed}
  <div class="boot">
    <Wordmark size={30} />
    <p>{failed}</p>
    <button class="btn" onclick={boot}>Try again</button>
  </div>
{:else if !hello}
  <div class="boot"><div class="pulse"><Wordmark size={30} /></div></div>
{:else if hello.setup || !hello.paired || door}
  {#key door}<Welcome {hello} start={door ?? 'login'} ondone={entered} onback={hello.paired ? () => { door = null; } : undefined} />{/key}
{:else if !hello.account}
  <Profiles ondone={entered} onother={(m) => (door = m)} onforget={async () => { await api.logout(true); dropCovers(true); boot(); }} />
{:else if hello.account.needsPassword}
  <NewPassword account={hello.account} ondone={boot} onleave={async () => { await api.logout(); boot(); }} />
{:else if app.switching}
  <Profiles current={hello.account.id} ondone={() => { app.switching = false; location.href = '/'; }} onother={(m) => (door = m)} />
{:else if app.settings}
  {#if playing}
    {#key app.route.params.id}
      {#await loadPlayer() then { default: Player }}
        <Player id={app.route.params.id} startAt={app.route.query.has('start') ? Number(app.route.query.get('start')) : null} shuffle={app.route.query.get('shuffle')} list={app.route.query.get('list')} />
      {/await}
    {/key}
  {:else}
    <div class="shell size-{app.size}" class:has-mini={!!music.current || !!gcast.current} class:has-two={!!music.current && !!gcast.current} class:titled={app.titled}>
      <Nav />
      <main bind:this={main}>
        {#if r.name === 'home'}
          <Home />
        {:else if r.name === 'movies'}
          {#key 'movie'}<Library kind="movie" />{/key}
        {:else if r.name === 'shows'}
          {#key 'show'}<Library kind="show" />{/key}
        {:else if r.name === 'anime'}
          <AnimePage section={r.params.section} pick={r.params.pick} />
        {:else if r.name === 'music'}
          {#key 'album'}<Library kind="album" />{/key}
        {:else if r.name === 'social' && r.params.section === 'people'}
          <SocialPeople />
        {:else if r.name === 'social' && r.params.section === 'edit'}
          <EditPage />
        {:else if r.name === 'social' && r.params.section === 'review' && r.params.id}
          {#key r.params.id}<ReviewPage id={r.params.id} />{/key}
        {:else if r.name === 'social' && r.params.section === 'list' && r.params.id}
          <ListPage id={r.params.id} />
        {:else if r.name === 'social'}
          <SocialPage />
        {:else if r.name === 'u'}
          {#key r.params.name}<svelte:boundary failed={broken} onerror={(e) => console.error(e)}><Profile name={r.params.name} /></svelte:boundary>{/key}
        {:else if r.name === 'clips'}
          <Clips />
        {:else if r.name === 'clip'}
          {#key r.params.id}<ClipPage id={r.params.id} shot={!!r.params.shot} />{/key}
        {:else if r.name === 'item'}
          {#key r.params.id}<svelte:boundary failed={broken} onerror={(e) => console.error(e)}><Item id={r.params.id} /></svelte:boundary>{/key}
        {:else if r.name === 'search'}
          <Search />
        {:else if r.name === 'browse'}
          {#key r.params.id}<svelte:boundary failed={broken} onerror={(e) => console.error(e)}><Browse id={r.params.id} /></svelte:boundary>{/key}
        {:else if r.name === 'person'}
          {#key r.params.id}<svelte:boundary failed={broken} onerror={(e) => console.error(e)}><Person id={r.params.id} /></svelte:boundary>{/key}
        {:else if r.name === 'watchlist'}
          <Watchlist />
        {:else if r.name === 'memories'}
          <Memories />
        {:else if r.name === 'tickets'}
          <Tickets />
        {:else if r.name === 'cast'}
          {#key r.params.source + r.params.key}<svelte:boundary failed={broken} onerror={(e) => console.error(e)}><CastPage source={r.params.source} person={r.params.key} /></svelte:boundary>{/key}
        {:else if r.name === 'add' && app.account?.mayUpload}
          <AddMedia />
        {:else if r.name === 'settings'}
          <Settings pane={r.params.pane} />
        {:else}
          <div class="boot">
            <p>Nothing here.</p>
            <button class="btn" onclick={() => app.navigate('/', true)}>Go home</button>
          </div>
        {/if}
      </main>
      <TitlePanel />
      <MiniPlayer />
      <CastRemote />
    </div>
  {/if}
  {#if !playing}<NowPlaying />{/if}
  {#if !playing}<NoticesPanel />{#if app.isAdmin}<PollMaker />{/if}{/if}
  <ItemMenu />
  <CollectSheet />
  <DownloadSheet />
  <SeenSheet />
  {#if app.memory}<MemorySheet ticket={app.memory} onclose={() => (app.memory = null)} onsaved={(t) => { if (app.memory) app.memory = t; }} />{/if}
  {#if app.review && !playing}<ReviewSheet />{/if}
  <SendSheet />
  <AwardSheet />
{/if}
{#if app.settings?.crt && !playing}<div class="crt crt-{app.settings.crtLevel ?? 2}" aria-hidden="true"></div>{/if}
<Toast />
{#if tv.on}<TvKeyboard />{/if}
{#if tv.on && !playing}<ShellUpdate />{/if}

<style>
  .broken { padding: calc(40px + var(--safe-top)) var(--gutter); display: grid; gap: 12px; justify-items: start; overflow-wrap: anywhere; }
  .broken p { margin: 0; }
  .shell {
    position: relative;
    z-index: 1;
    min-height: 100dvh;
    overflow-x: clip; /* a page coming in from the side */
  }
  :global(.page-gone) { position: fixed; inset: 0; overflow: hidden; pointer-events: none; }
  :global(.page-gone *) { animation: none !important; transition: none !important; }
  main {
    min-height: 100dvh;
    background: transparent;
    overflow-x: clip; /* Safari counted a row running off the side as page width: the page slid sideways */
  }
  .size-compact {
    /* The bar reaches a little into the home indicator's space, as Apple's own do: together with
       --safe-bottom this is its height. */
    --tabbar: calc(58px + max(4px, var(--safe-bottom) - 14px) - var(--safe-bottom));
  }
  .size-compact main {
    padding-bottom: calc(var(--tabbar) + var(--safe-bottom) + 16px);
  }
  .has-mini main {
    padding-bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 92px);
  }
  .has-two main {
    padding-bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 162px);
  }
  /* An open title covers the tab bar of a phone, not what's playing. */
  .titled.size-compact :global(:is(.mini, .cbar)) {
    --tabbar: 0px;
    z-index: 62;
  }
  .size-medium {
    --rail: calc(78px + var(--safe-left));
    --gutter: 20px;
  }
  .size-regular {
    --rail: calc(232px + var(--safe-left)); /* the menu and the gap before it (Nav) */
    --gutter: 32px;
  }
  .size-medium main,
  .size-regular main {
    margin-left: var(--rail);
    padding-bottom: calc(var(--safe-bottom) + 24px);
  }
  .shell, .boot { animation: fade 0.24s ease-out; }
  .boot {
    position: relative;
    z-index: 1;
    min-height: 100dvh;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 18px;
    padding: 24px;
    text-align: center;
  }
  .pulse {
    animation: pulse 1.6s var(--ease-in-out) infinite;
  }
  @keyframes pulse {
    0%, 100% { opacity: 0.4; transform: scale(0.96); }
    50% { opacity: 1; transform: scale(1); }
  }
</style>
