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
  import AwardToast from './components/AwardToast.svelte';
  import Toast from './components/Toast.svelte';
  import Welcome from './pages/Welcome.svelte';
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
  import ProfileMenu from './components/ProfileMenu.svelte';
  import PollMaker from './components/PollMaker.svelte';
  import MessagesPanel from './components/MessagesPanel.svelte';
  import { notices } from './lib/notices.svelte';
  import { live } from './lib/live';
  import { hearGuesses } from './lib/guesses';
  hearGuesses();
  import { messages } from './lib/messages.svelte';
  import { online } from './lib/online.svelte';
  import { cards, joinParty } from './lib/party.svelte';
  import { swiping } from './lib/swipe.svelte';
  import { watching } from './lib/watching.svelte';
  import SwipeSheet from './components/SwipeSheet.svelte';
  import PartyCards from './components/PartyCards.svelte';
  import PartySheet from './components/PartySheet.svelte';
  import Watchlist from './pages/Watchlist.svelte';
  import BallotBox from './pages/BallotBox.svelte';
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
  import Scrapbook from './pages/Scrapbook.svelte';
  import CastPage from './pages/CastPage.svelte';
  import CollectSheet from './components/CollectSheet.svelte';
  import SeenSheet from './components/SeenSheet.svelte';
  import MemorySheet from './components/MemorySheet.svelte';
  import { awards } from './lib/awards.svelte';
  import ListPage from './pages/ListPage.svelte';
  import AwardSheet from './components/AwardSheet.svelte';
  import SendSheet from './components/SendSheet.svelte';
  import ReviewSheet from './components/ReviewSheet.svelte';
  import TvKeyboard from './components/TvKeyboard.svelte';
  import ShellUpdate from './components/ShellUpdate.svelte';
  import { tv, focus } from './lib/tv';
  import CastRemote from './components/CastRemote.svelte';
  import { gcast } from './lib/gcast.svelte';
  import Wordmark from './components/Wordmark.svelte';
  // The player pulls in hls.js and the subtitle renderers: load it only when something plays.
  const loadPlayer = () => import('./pages/Player.svelte');

  let hello = $state<Hello | null>(null);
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
    ? ['home', 'movies', 'shows', 'social', 'search', 'anime', 'clips', 'scrapbook', 'watchlist', 'ballot', 'add', 'settings']
    : ['search', 'home', 'movies', 'shows', 'anime', 'social', 'clips', 'scrapbook', 'watchlist', 'ballot', 'add', 'settings']);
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
  const canSwipe = $derived(app.titled || r.name === 'item' || r.name === 'cast' || r.name === 'browse' || r.name === 'person' || r.name === 'clip' || r.name === 'u' || (r.name === 'social' && !!r.params.section) || (r.name === 'anime' && !!r.params.pick) || (r.name === 'settings' && !!r.params.pane && app.size === 'compact'));

  const signedIn = $derived(!!hello?.account && !hello.account.needsPassword && !!app.settings);
  $effect(() => { if (signedIn) return live.connect(); });
  $effect(() => {
    app.playing = playing;
    if (!playing) return;
    app.notices = false;
    app.mine = false;
    app.chat = null;
  });
  // A tapped notification can open /notifications or someone's messages: Home, with that pop-up over it.
  $effect(() => {
    if (!['notifications', 'messages'].includes(app.route.name) || !hello?.account) return;
    const chat = app.route.name === 'messages' ? app.route.params.id : null;
    // Once this page is drawn: a page can't be swapped in the middle of drawing one.
    queueMicrotask(() => {
      app.navigate('/', true);
      if (chat !== null) messages.open(chat);
      else app.notices = true;
    });
  });

  // An invitation tapped in a notification.
  $effect(() => {
    if (!['party', 'swipe'].includes(app.route.name) || !hello?.account || !app.settings) return;
    const id = app.route.params.id, swipe = app.route.name === 'swipe';
    queueMicrotask(() => {
      app.navigate('/', true);
      if (id) void (swipe ? swiping.join(id) : joinParty(id));
    });
  });

  // TV: put the focus ring on each new page (and on the first screen once the server answers).
  $effect(() => {
    void app.route;
    void hello;
    void failed;
    if (tv.on) focus.pageChanged();
  });

  async function boot() {
    failed = '';
    forgetPages();
    social.reset();
    notices.reset();
    messages.reset();
    online.reset();
    cards.reset();
    swiping.reset();
    watching.reset();
    awards.reset();
    clipView.all = null;
    try {
      hello = await api.hello();
      app.version = hello.version;
      app.account = hello.account ?? null;
      app.clips = !!hello.clips;
      if (hello.paired && hello.account && !hello.account.needsPassword) {
        await app.loadSettings();
        if (!tv.on) warmTabs();
      }
    } catch (e) {
      failed = (e as Error).message || 'Can’t reach the Lightcone server.';
    }
  }

  /** Signed in. If someone was here before, the page loads again so nothing of theirs stays. */
  function entered() {
    if (app.settings) location.href = '/';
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
    whenUnpaired(() => {
      if (!hello) return;
      forgetPages();
      hello = { ...hello, account: null };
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
{:else if hello.setup || !hello.account}
  <Welcome {hello} ondone={entered} />
{:else if hello.account.needsPassword}
  <NewPassword account={hello.account} ondone={boot} onleave={async () => { await api.logout(); dropCovers(true); boot(); }} />
{:else if app.settings}
  {#if playing}
    {#key `${app.route.params.id} ${app.route.query.get('party') ?? ''}`}
      {#await loadPlayer() then { default: Player }}
        <Player id={app.route.params.id} startAt={app.route.query.has('start') ? Number(app.route.query.get('start')) : null} shuffle={app.route.query.get('shuffle')} list={app.route.query.get('list')} party={app.route.query.get('party')} />
      {/await}
    {/key}
  {:else}
    <div class="shell size-{app.size}" class:has-mini={!!gcast.current} class:titled={app.titled}>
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
        {:else if r.name === 'social' && r.params.section === 'people'}
          <SocialPeople />
        {:else if r.name === 'social' && r.params.section === 'edit'}
          <EditPage />
        {:else if r.name === 'social' && r.params.section === 'review' && r.params.id}
          {#key r.params.id}<ReviewPage id={r.params.id} />{/key}
        {:else if r.name === 'social' && r.params.section === 'scene' && r.params.id}
          {#key r.params.id}<ReviewPage id={r.params.id} scene />{/key}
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
        {:else if r.name === 'ballot'}
          <BallotBox />
        {:else if r.name === 'scrapbook'}
          <Scrapbook />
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
      <CastRemote />
    </div>
  {/if}
  {#if !playing}<NoticesPanel /><MessagesPanel /><ProfileMenu />{#if app.isAdmin}<PollMaker />{/if}{/if}
  <ItemMenu />
  <CollectSheet />
  <SeenSheet />
  {#if app.memory}<MemorySheet ticket={app.memory} onclose={() => (app.memory = null)} onsaved={(t) => { if (app.memory) app.memory = t; }} />{/if}
  {#if app.review && !playing}<ReviewSheet />{/if}
  <SendSheet />
  {#if !playing}<PartyCards /><PartySheet /><SwipeSheet />{/if}
  <AwardSheet />
{/if}
{#if app.settings?.crt && !playing}<div class="crt crt-{app.settings.crtLevel ?? 2}" aria-hidden="true"></div>{/if}
<Toast />
{#if signedIn}{#key app.account?.id}<AwardToast />{/key}{/if}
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
  /* An open title covers the tab bar of a phone, not what's playing. */
  .titled.size-compact :global(.cbar) {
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
