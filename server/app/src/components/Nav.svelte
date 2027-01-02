<script lang="ts">
  // Navigation that follows the window's size class: a bottom tab bar on phones in portrait, an icon
  // rail in between, and the desktop's full sidebar on iPad.
  import Icon from './Icon.svelte';
  import Avatar from './Avatar.svelte';
  import Sheet from './Sheet.svelte';
  import Wordmark from './Wordmark.svelte';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { notices } from '../lib/notices.svelte';
  import { live } from '../lib/live';
  import { messages } from '../lib/messages.svelte';
  import { MENU, watchlist } from '../lib/places';
  import { updates } from '../lib/updates.svelte';
  import { social } from '../lib/social.svelte';
  import { appear, still } from '../lib/motion';

  /** Room for a search field under the logo. Elsewhere Search is an entry like the others. */
  const boxed = $derived(app.size === 'regular' && !tv.on);
  const search = { id: 'search', path: '/search', label: 'Search', icon: 'search' };

  const tabs = $derived([
    // The icon rail has it on top too, where the field is on wider screens.
    ...(app.size === 'medium' && !tv.on ? [search] : []),
    { id: 'home', path: '/', label: 'Home', icon: 'home' },
    { id: 'movies', path: '/movies', label: 'Movies', icon: 'film' },
    { id: 'shows', path: '/shows', label: 'Shows', icon: 'tv' },
    { id: 'anime', path: '/anime', label: 'Anime', icon: 'anime' },
    { id: 'social', path: '/social', label: 'Social', icon: 'social' },
    ...(app.clips ? [{ id: 'clips', path: '/clips', label: 'Clips', icon: 'gamepad' }] : []),
    // What the menu on your name holds isn't here too (lib/places.ts).
    ...(MENU.includes(watchlist) ? [] : [watchlist]),
    { id: 'scrapbook', path: '/scrapbook', label: 'Scrapbook', icon: 'ticket' },
    ...(app.size === 'compact' || tv.on ? [search] : []),
  ]);
  // A phone has room for six with their names. The rest are one tap away under More.
  const FEW = ['home', 'movies', 'shows', 'social', 'search'];
  const front = $derived(FEW.map((id) => tabs.find((t) => t.id === id)!));
  const rest = $derived(tabs.filter((t) => !FEW.includes(t.id)));
  let moreOpen = $state(false);
  /** Your own page, and editing it, belong to your name at the bottom. On a phone it's under Social, like everyone's. */
  const mine = $derived(app.size !== 'compact' && !!app.account && (app.here.name === 'u'
    ? app.here.params.name.toLowerCase() === app.account.username.toLowerCase()
    : app.here.name === 'social' && app.here.params.section === 'edit'));
  /** The menu entry a page a level down belongs to. */
  const under: Record<string, string> = { item: '', u: 'social', browse: 'search' };
  const current = $derived(mine || (app.size !== 'compact' && MENU.some((p) => p.id === app.here.name)) ? 'me' : app.here.name === 'clip' ? (app.here.params.shot ? 'social' : 'clips') : under[app.here.name] ?? app.here.name);
  /** On the entry's own page. From a page further down, its entry leads back up to it. */
  const atRoot = $derived(!(app.here.name in under) && app.here.name !== 'clip' && !(app.here.name === 'social' && app.here.params.section) && !(app.here.name === 'anime' && app.here.params.pick)
    && !(app.here.name === 'settings' && app.here.params.pane && app.size !== 'regular'));

  function go(path: string, id: string) {
    if (current === id && app.titled) return app.closeTitle();
    if (current === id && atRoot) {
      window.scrollTo({ top: 0, behavior: 'smooth' });
      return;
    }
    app.navigate(path);
  }

  // The number on the bell, looked up now and then.
  $effect(() => {
    const look = () => { if (!document.hidden) { void notices.refresh(); void social.refresh(); void updates.refresh(); } };
    look();
    const timer = setInterval(look, 60000);
    document.addEventListener('visibilitychange', look);
    const deaf = live.on('report', () => void notices.refresh());
    return () => { clearInterval(timer); deaf(); document.removeEventListener('visibilitychange', look); };
  });

  $effect(() => live.keepLooking(() => void messages.refresh(), 20000));

  // The marker glides to the page that is open; the menu itself never moves.
  let side = $state<HTMLElement>();
  let mark = $state<HTMLElement>();
  let marked = false;
  $effect(() => {
    void current;
    void tabs;
    if (!side || !mark) return void (marked = false);
    const put = (glide: boolean) => {
      const on = side?.querySelector<HTMLElement>('.item.on:not([data-pop]), .who.on');
      if (!mark) return;
      mark.style.transition = glide ? '' : 'none';
      mark.style.opacity = on ? '1' : '0';
      if (on) {
        mark.style.transform = `translate(${on.offsetLeft}px, ${on.offsetTop}px)`;
        mark.style.width = `${on.offsetWidth}px`;
        mark.style.height = `${on.offsetHeight}px`;
      }
    };
    put(marked && !still() && mark.style.opacity === '1');
    marked = true;
    let first = true;
    const sized = new ResizeObserver(() => { if (first) first = false; else put(false); });
    sized.observe(side);
    return () => sized.disconnect();
  });

  let field = $state<HTMLInputElement>();
  const mac = /Mac|iP(hone|ad)/.test(navigator.platform);
  /** Typing anywhere opens the results; the field stays where it is, so the cursor does too. */
  function typed() {
    const q = app.search.trim();
    if (app.route.name === 'search') window.scrollTo(0, 0);
    else if (q) app.navigate(`/search?q=${encodeURIComponent(q)}`);
  }
  function sent(e: SubmitEvent) {
    e.preventDefault();
    if (app.route.name !== 'search') app.navigate('/search');
    // Puts the keyboard of a tablet away, so the results are in view.
    if (matchMedia('(pointer: coarse)').matches) field?.blur();
  }
</script>

{#if app.size === 'compact'}
  <nav class="tabbar" aria-label="Main">
    {#each front as t (t.id)}
      <button class="tab" class:on={current === t.id} onclick={() => go(t.path, t.id)} aria-label={t.label}>
        <Icon name={t.icon} size={23} />
        <span class="label">{t.label}</span>
        
      </button>
    {/each}
    <button class="tab" class:on={rest.some((t) => t.id === current)} onclick={() => (moreOpen = true)} aria-label="More" aria-haspopup="dialog">
      <Icon name="more" size={23} stroke={3.4} />
      <span class="label">More</span>
    </button>
  </nav>
  <Sheet open={moreOpen} onclose={() => (moreOpen = false)} title="More">
    <div class="rest">
      {#each rest as t (t.id)}
        <button class="item" class:on={current === t.id} onclick={() => { moreOpen = false; go(t.path, t.id); }}>
          <Icon name={t.icon} size={23} /><span class="label">{t.label}</span>
        </button>
      {/each}
    </div>
  </Sheet>
{:else}
  <nav class="side" class:rail={app.size === 'medium'} aria-label="Main" bind:this={side}>
    <span class="mark" bind:this={mark} aria-hidden="true"></span>
    {#if app.size === 'regular'}
      <button class="brand" onclick={() => go('/', 'home')} aria-label="Home">
        <Wordmark size={24} />
      </button>
    {:else}
      <div class="brand-gap"></div>
    {/if}
    {#if boxed}
      <form class="find" class:on={current === 'search'} role="search" onsubmit={sent}>
        <Icon name="search" size={18} />
        <input
          bind:this={field}
          bind:value={app.search}
          data-search
          type="search"
          placeholder="Search"
          aria-label="Search"
          enterkeyhint="search"
          autocomplete="off"
          autocapitalize="off"
          spellcheck="false"
          onclick={() => app.route.name !== 'search' && app.navigate('/search')}
          oninput={typed}
          onkeydown={(e) => { if (e.key === 'Escape' && !app.search) field?.blur(); }}
        />
        {#if app.search}
          <button type="button" class="clear" onclick={() => { app.search = ''; field?.focus(); }} aria-label="Clear"><Icon name="x" size={16} /></button>
        {:else}
          <kbd aria-hidden="true" translate="no">{mac ? '⌘K' : 'Ctrl K'}</kbd>
        {/if}
      </form>
    {/if}
    <div class="items">
      {#each tabs as t (t.id)}
        <button class="item" class:on={current === t.id} onclick={() => go(t.path, t.id)} aria-label={t.label} title={t.label}>
          <Icon name={t.icon} />
          {#if app.size === 'regular'}<span class="label">{t.label}</span>{/if}
          
        </button>
      {/each}
    </div>
    <button class="item" class:on={app.chat !== null} data-pop="messages" onclick={() => (app.chat === null ? messages.open() : messages.close())} aria-label="Messages" title="Messages" aria-haspopup="dialog" aria-expanded={app.chat !== null}>
      <Icon name="mail" />
      {#if app.size === 'regular'}<span class="label">Messages</span>{/if}
      {#if messages.unread}<span in:appear class="count">{messages.unread > 99 ? '99+' : messages.unread}</span>{/if}
    </button>
    <button class="item" class:on={app.notices} data-pop="notices" onclick={() => (app.notices = !app.notices)} aria-label="Notifications" title="Notifications" aria-haspopup="dialog" aria-expanded={app.notices}>
      <Icon name="bell" />
      {#if app.size === 'regular'}<span class="label">Notifications</span>{/if}
      {#if notices.count}<span in:appear class="count">{notices.count > 99 ? '99+' : notices.count}</span>{/if}
    </button>
    <div class="me">
      {#if app.account}
        <button class="item who" class:on={current === 'me'} class:open={app.mine} data-pop="me" onclick={() => (app.mine = !app.mine)} aria-label="You" title={app.size === 'regular' ? undefined : 'You'} aria-haspopup="menu" aria-expanded={app.mine}>
          <span class="face"><Avatar account={app.account} size={app.size === 'regular' ? 28 : 30} />{#if notices.got?.polls}<span in:appear class="ready" title="A poll is waiting for your vote"></span>{/if}</span>
          {#if app.size === 'regular'}<span class="label" translate="no">{app.account.name}</span>{/if}
        </button>
      {/if}
      <button class="item cog" class:on={current === 'settings'} onclick={() => go('/settings', 'settings')} aria-label={updates.ready ? 'Settings, update ready' : 'Settings'} title={updates.ready ? 'Settings, update ready' : 'Settings'}>
        <Icon name="settings" />
        {#if updates.ready}<span in:appear class="ready"></span>{/if}
      </button>
    </div>
  </nav>
{/if}

<style>
  .tabbar {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 50;
    display: flex;
    justify-content: space-around;
    padding: 6px calc(4px + var(--safe-right)) max(4px, var(--safe-bottom) - 14px) calc(4px + var(--safe-left));
    /* Solid instead of blurred: a blur here is redrawn with every frame of the backdrop. */
    background: var(--bg);
    border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
  }
  .tab {
    flex: 1;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 3px;
    min-width: 0;
    min-height: 51px;
    padding-top: 4px;
    color: var(--dim);
    font-size: 10.5px;
    font-weight: 600;
  }
  .rest { display: flex; flex-direction: column; gap: 4px; padding-bottom: 8px; }
  .rest .item { width: 100%; min-height: 52px; font-size: 16px; color: var(--text); }
  .tab:active {
    opacity: 0.6;
  }
  .tab { position: relative; }
  .rail .item .count { position: absolute; top: 2px; left: calc(50% + 4px); min-width: 18px; margin: 0; padding: 0 5px; font-size: 11px; line-height: 17px; }
  .tab.on {
    color: var(--accent-text);
  }

  .side {
    /* A shape of its own, with the backdrop showing all round it. No blur: it would be redrawn with
       every frame of the backdrop. */
    position: fixed;
    top: max(var(--gap), var(--safe-top));
    bottom: max(var(--gap), var(--safe-bottom));
    left: calc(var(--gap) + var(--safe-left));
    z-index: 50;
    --gap: 12px;
    width: 220px;
    padding: 16px 10px 10px;
    display: flex;
    flex-direction: column;
    gap: 3px;
    background: color-mix(in srgb, var(--panel) 88%, transparent);
    overflow-y: auto;
    scrollbar-width: none;
    border: max(1px, var(--hairline)) solid color-mix(in srgb, var(--line) 75%, transparent);
    border-radius: calc(var(--radius-lg) * 1.2);
    box-shadow: 0 18px 50px -12px rgba(0, 0, 0, 0.55);
  }
  .side.rail {
    --gap: 8px;
    width: 70px;
    align-items: center;
    padding-inline: 8px;
  }
  .brand {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 6px 10px 22px;
  }
  .brand-gap { height: 0; }
  .find {
    flex: none;
    display: flex;
    align-items: center;
    gap: 10px;
    min-height: 42px;
    margin-bottom: 12px;
    padding: 0 6px 0 12px;
    color: var(--dim);
    background: rgba(var(--text-rgb), 0.06);
    border: 1px solid var(--line);
    border-radius: var(--radius);
    transition: border-color 0.15s;
    cursor: text;
  }
  .find:focus-within, .find.on { border-color: var(--accent); }
  .find input {
    flex: 1;
    min-width: 0;
    min-height: 40px;
    padding: 0;
    border: 0;
    outline: none;
    background: none;
    color: var(--text);
    font: inherit;
    font-size: 14.5px;
  }
  .find input::placeholder { color: var(--dim); opacity: 1; }
  .find input::-webkit-search-cancel-button { display: none; }
  .find input:focus ~ kbd { visibility: hidden; }
  .find kbd {
    flex: none;
    margin-right: 6px;
    font: inherit;
    font-size: 11.5px;
    opacity: 0.8;
  }
  .find .clear {
    flex: none;
    width: 32px;
    height: 32px;
    display: grid;
    place-items: center;
    color: var(--dim);
  }
  /* 16px stops iPadOS zooming into the field; a tablet has no use for the shortcut. */
  @media (pointer: coarse) {
    .find input { font-size: 16px; }
    .find kbd { display: none; }
  }
  .count {
    min-width: 20px;
    margin-left: auto;
    padding: 1px 6px;
    border-radius: 10px;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 12px;
    font-weight: 700;
    text-align: center;
  }
  .items {
    display: flex;
    flex-direction: column;
    gap: 3px;
    flex: 1 0 auto;
  }
  .item {
    position: relative;
    display: flex;
    align-items: center;
    gap: 14px;
    flex: none;
    min-height: 42px;
    padding: 0 12px;
    border-radius: var(--radius);
    color: var(--dim);
    font-weight: 500;
    font-size: 14.5px;
  }
  .rail .item {
    padding: 0;
    width: 52px;
    justify-content: center;
  }
  @media (hover: hover) {
    .item:hover {
      color: var(--text);
      background: rgba(var(--text-rgb), 0.06);
    }
  }
  .item.on {
    color: var(--bright);
    font-weight: 600;
    background: rgba(var(--accent-rgb), 0.2);
  }
  .side .item.on:not([data-pop]), .side .who.on { background: none; }
  .side .who.open:not(.on) { color: var(--bright); background: rgba(var(--accent-rgb), 0.2); }
  /* Your name, and the cogwheel beside it. On the icon rail it stands above your picture. */
  .me { display: flex; gap: 3px; flex: none; }
  .me .who { flex: 1; min-width: 0; }
  .who .label { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .me .who { gap: 11px; }
  .rail .me .who { gap: 0; }
  .face { position: relative; display: flex; flex: none; }
  .face .ready { top: -3px; left: auto; right: -3px; }
  .me .cog { width: 42px; padding: 0; justify-content: center; }
  .rail .me { flex-direction: column-reverse; }
  .rail .me .who { flex: none; }
  .rail .me .cog { width: 52px; }
  .ready { position: absolute; top: 8px; left: calc(50% + 5px); width: 9px; height: 9px; border-radius: 50%; background: var(--accent); box-shadow: 0 0 0 2px var(--panel); }
  .mark {
    position: absolute;
    top: 0;
    left: 0;
    border-radius: var(--radius);
    background: rgba(var(--accent-rgb), 0.2);
    pointer-events: none;
    transition: transform 0.36s cubic-bezier(0.3, 0.9, 0.3, 1), opacity 0.2s;
  }
  .item.on :global(svg) {
    color: var(--accent-text);
  }
</style>
