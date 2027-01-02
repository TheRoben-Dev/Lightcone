<script lang="ts">
  // What you and one person or a group wrote, with the box to write in under it. Movies and shows are cards that open.
  import { tick, untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { api, ApiError, get } from '../lib/api';
  import { fit } from '../lib/actions';
  import { fresh, peek } from '../lib/cache';
  import { clock, locale } from '../lib/i18n.svelte';
  import { live } from '../lib/live';
  import { messages, messagesApi, type Chat, type Draft, type Marked, told, type Message, type News, type With } from '../lib/messages.svelte';
  import { openPerson, social } from '../lib/social.svelte';
  import { appear, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import { gifs, type Gif } from '../lib/gifs.svelte';
  import { names, type Throw } from '../lib/houseKinds';
  import { joinParty } from '../lib/party.svelte';
  import { swiping } from '../lib/swipe.svelte';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import { guessApi, type Ahead } from '../lib/guesses';
  import GuessCard from './GuessCard.svelte';
  import GuessRow from './GuessRow.svelte';
  import GifPicker from './GifPicker.svelte';
  import HouseArt from './HouseArt.svelte';
  import HouseRow from './HouseRow.svelte';
  import Icon from './Icon.svelte';
  import SceneCard from './SceneCard.svelte';
  import TitlePicker from './TitlePicker.svelte';

  let { id, onmet }: { id: string; onmet: (p: With) => void } = $props();
  // svelte-ignore state_referenced_locally
  const who = id, path = messagesApi.path(who);
  const had = peek<Chat>(path);
  let list = $state.raw<Message[]>(had?.messages ?? []);
  let more = $state(had?.more ?? false);
  let may = $state(had?.may ?? true);
  let loaded = $state(!!had);
  let met = $state.raw<With | null>(had?.with ?? null);
  const group = $derived(met?.group);
  const others = $derived(group?.people.filter((p) => p.id !== app.account?.id).map((p) => p.id) ?? [who]);
  let error = $state('');
  let box = $state<HTMLElement>();
  export const log = () => box;
  const toEnd = () => { if (box) box.scrollTop = box.scrollHeight; };
  const atEnd = () => !box || box.scrollHeight - box.scrollTop - box.clientHeight < 80;

  let gone = false;
  let loading = false;
  /** The chat changed while it was being asked for: that answer may miss it, so ask once more. */
  let again = false;
  async function load() {
    if (loading || pending.some((p) => p.state === 'sending')) return void (again = true);
    loading = true;
    again = false;
    try {
      const got = await fresh<Chat>(path, 10_000);
      if (!got || gone || again) return;
      const now = got.data, end = atEnd(), first = !loaded;
      // What was read further back stays, as long as it joins up with the latest part.
      const i = now.messages.length ? list.findIndex((m) => m.id === now.messages[0].id) : -1;
      if (i <= 0) more = now.more;
      list = i > 0 ? [...list.slice(0, i), ...now.messages] : now.messages;
      may = now.may;
      loaded = true;
      error = '';
      met = now.with;
      onmet(now.with);
      name = now.with.name;
      see();
      if (end || first) await tick().then(toEnd);
    } catch (e) {
      // Out of the group: back to the list.
      if (!gone && who.startsWith('g-') && e instanceof ApiError && e.status === 404) {
        app.notify(e.message);
        void messages.refresh();
        return messages.open();
      }
      if (!loaded) error = (e as Error).message;
    } finally {
      loading = false;
      catchUp();
    }
  }
  const catchUp = () => { if (again && !gone) void load(); };
  function hear(n: News) {
    if (n.with !== who) return;
    const m = n.message;
    // A title sent again takes the place of the first, so that one is looked up.
    if (!m || m.mine || m.title || m.event || !loaded) return void load();
    if (loading) again = true;
    if (list.some((x) => x.id === m.id)) return;
    const end = atEnd();
    list = [...list, m];
    see();
    if (end) void tick().then(toEnd);
  }
  // ---- reactions: put on a message, and flying over the chat of both
  const air: { thrown: ((kind: Throw, name: string, seed: number, house: boolean) => void) | null } = { thrown: null };
  /** What draws them comes with the first chat that is opened, not with the site. */
  const show = import('./HouseShow.svelte').then((m) => m.default).catch(() => null);
  let boomed = -Infinity;
  function fly(kind: Throw, seed: number) {
    const now = performance.now();
    // It hides the chat for a moment, so not again and again.
    if (kind === 'boom' && now - boomed < 20_000) return;
    if (kind === 'boom') boomed = now;
    air.thrown?.(kind, '', seed, false);
  }
  const marked = (message: string, marks: Message['marks']) => {
    const end = atEnd();
    list = list.map((m) => (m.id === message ? { ...m, marks } : m));
    if (end) stay();
  };
  /** Keeps the end in view while something there opens. */
  function stay() {
    const until = performance.now() + 320;
    const go = () => { toEnd(); if (!gone && performance.now() < until) requestAnimationFrame(go); };
    void tick().then(go);
  }
  function hearMark(n: Marked) {
    if (n.with !== who) return;
    if (loading) again = true;
    marked(n.message, n.marks);
    // Your own flew when you put it there.
    if (!n.mine && n.seed !== null) fly(n.kind, n.seed);
  }
  async function mark(m: Message, kind: Throw) {
    tapped = '';
    const had = m.marks ?? [], x = had.find((k) => k.kind === kind), on = !x?.mine, seed = Math.floor(Math.random() * 2 ** 32);
    marked(m.id, x ? had.map((k) => (k === x ? { ...k, mine: on, count: k.count + (on ? 1 : -1) } : k)).filter((k) => k.count) : [...had, { kind, mine: true, count: 1 }]);
    if (on) fly(kind, seed);
    try {
      const got = await messagesApi.mark(who, m.id, { kind, on, seed });
      if (loading) again = true;
      marked(m.id, got.marks);
    } catch (e) {
      app.notify(e instanceof ApiError ? e.message : 'The server can’t be reached.', 'error');
      void load();
    }
  }

  let seen = '';
  function see() {
    const last = list.filter((m) => !m.mine && !m.event).at(-1);
    if (!last || last.id === seen || document.hidden) return;
    seen = last.id;
    messagesApi.see(who, last.at).then(() => messages.refresh()).catch(() => (seen = ''));
  }
  $effect(() => {
    untrack(() => { if (had) onmet(had.with); toEnd(); });
    const deaf = live.on('chat', hear), deafer = live.on('mark', hearMark), stop = untrack(() => live.keepLooking(() => void load(), 3000));
    return () => { gone = true; deaf(); deafer(); stop(); };
  });

  let fetching = $state(false);
  async function earlier() {
    fetching = true;
    try {
      const got = await get<Chat>(messagesApi.before(who, list[0].id));
      const low = box ? box.scrollHeight - box.scrollTop : 0;
      list = [...got.messages, ...list];
      more = got.more;
      await tick();
      if (box) box.scrollTop = box.scrollHeight - low;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      fetching = false;
    }
  }

  // ---- writing
  const draft = messages.drafts[who];
  let text = $state(draft?.text ?? '');
  let item = $state.raw(draft?.item ?? null);
  let guess = $state(draft?.guess ?? 0);
  let name = $state(had?.with.name ?? '');
  /** Whether a guess goes with the title that is picked. */
  let ahead = $state.raw<Ahead[string] | null>(null);
  $effect(() => {
    const id = item?.id;
    ahead = null;
    if (id) guessApi.ahead(id).then((a) => { if (item?.id === id) ahead = a[who] ?? null; }).catch(() => {});
  });
  $effect(() => { messages.drafts[who] = { text, item, guess }; });
  let picking = $state(false);
  let partying = $state(false);
  let field = $state<HTMLTextAreaElement | null>(null);
  $effect(() => { if (loaded && may && !tv.on && matchMedia('(hover: hover)').matches) untrack(() => field?.focus({ preventScroll: true })); });

  /** What you sent shows at once, and the server gets it behind that, in the same order. */
  type Sending = Message & { state: 'sending' | 'failed'; item: Draft['item'] };
  let pending = $state.raw<Sending[]>([]);
  const all = $derived<(Message & { state?: Sending['state'] })[]>([...list, ...pending]);
  let line = Promise.resolve();
  const opened = Math.random().toString(36).slice(2, 12);
  let count = 0;
  function send(e: Event) {
    e.preventDefault();
    if (!text.trim() && !item) return;
    const p: Sending = {
      id: `mine-${opened}-${++count}`, mine: true, at: new Date().toISOString(), text: text.trim(), item, state: 'sending',
      title: item && { name: item.title, kind: item.kind, year: item.year, poster: item.poster, url: '' },
      guess: item && guess ? { id: '', state: 'open', points: guess, rating: 0, had: false } : null,
    };
    text = '';
    item = null;
    guess = 0;
    put(p);
    field?.focus({ preventScroll: true });
  }
  function put(p: Sending) {
    pending = [...pending, p];
    line = line.then(() => deliver(p));
    void tick().then(toEnd);
  }
  let giffing = $state(false);
  void gifs.load();
  function sendGif(g: Gif) {
    giffing = false;
    put({ id: `mine-${opened}-${++count}`, mine: true, at: new Date().toISOString(), gif: g, item: null, state: 'sending' });
  }
  async function deliver(p: Sending) {
    try {
      const m = await messagesApi.send(who, { text: p.text ?? '', itemId: p.item?.id, guess: p.guess?.points, gif: p.gif ?? undefined, key: p.id });
      const end = atEnd();
      list = [...list.filter((x) => x.id !== m.id), m];
      pending = pending.filter((x) => x.id !== p.id);
      // The same title, sent again before it was read, takes the place of the first.
      if (m.title || loading) again = true;
      if (end) void tick().then(toEnd);
    } catch (err) {
      app.notify(err instanceof ApiError ? err.message : 'Your message wasn’t sent. The server can’t be reached.', 'error');
      pending = pending.map((x) => (x.id === p.id ? { ...x, state: 'failed' } : x));
      // Nobody is looking any more: it waits in the box for next time.
      const d = messages.drafts[who];
      if (gone && !p.gif && !d?.text && !d?.item) messages.drafts[who] = { text: p.text ?? '', item: p.item, guess: p.guess?.points };
    }
    if (!loading && !pending.some((x) => x.state === 'sending')) catchUp();
  }
  function retry(id: string) {
    const p = pending.find((x) => x.id === id);
    if (!p) return;
    const now: Sending = { ...p, state: 'sending', at: new Date().toISOString() };
    pending = [...pending.filter((x) => x.id !== id), now];
    line = line.then(() => deliver(now));
  }
  function key(e: KeyboardEvent) {
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && matchMedia('(hover: hover)').matches) send(e);
  }

  /** The message that was tapped: its time shows, the reactions, and Delete on your own. */
  let tapped = $state('');
  function tap(id: string) {
    if (atEnd() && id === all.at(-1)?.id) stay();
    tapped = tapped === id ? '' : id;
  }
  async function drop(m: Message) {
    if (!confirm(group ? 'Delete this message for everyone?' : 'Delete this message for both of you?')) return;
    try {
      await messagesApi.remove(who, m.id);
      if (loading) again = true;
      list = list.filter((x) => x.id !== m.id);
      void messages.refresh();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const day = (m?: Message) => (m ? new Date(m.at).toDateString() : '');
  function dayName(m: Message): string {
    const d = new Date(m.at), now = new Date();
    if (day(m) === now.toDateString()) return 'Today';
    if (day(m) === new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1).toDateString()) return 'Yesterday';
    return d.toLocaleDateString(locale(), { weekday: 'short', day: 'numeric', month: 'short', year: d.getFullYear() === now.getFullYear() ? undefined : 'numeric' });
  }
  /** The last of a few written in one go carries their time. */
  const ends = (i: number) => {
    const m = all[i], next = all[i + 1];
    return !next || next.mine !== m.mine || next.from?.id !== m.from?.id && !m.mine || !!next.event || Date.parse(next.at) - Date.parse(m.at) > 5 * 60000;
  };
</script>

{#snippet react(m: Message & { state?: string })}
  {#if may && !m.state}<button class="add" class:on={tapped === m.id} onclick={() => tap(m.id)} aria-label="React" title="React" aria-expanded={tapped === m.id}><Icon name="react" size={17} /></button>{/if}
{/snippet}

<div class="chat">
  {#if giffing}<GifPicker onpick={sendGif} onclose={() => { giffing = false; void tick().then(toEnd); }} />{/if}
  <div class="log" class:away={giffing} bind:this={box} role="log" aria-label="Messages">
    {#if more}<button class="btn ghost early" disabled={fetching} onclick={earlier}>Show earlier</button>{/if}
    {#if error}<p in:appear class="dim note">{error}</p>
    {:else if loaded && !all.length}<p in:appear class="dim note">Nothing here yet. Say hi, or send a movie or show.</p>{/if}
    {#each all as m, i (m.id)}
      {#if day(m) !== day(all[i - 1])}<div class="day dim">{dayName(m)}</div>{/if}
      {#if m.event}<p class="event dim" translate="no">{told(m.event, app.account?.id)}</p>
      {:else}
      {#if m.from && !m.mine && (i === 0 || !!all[i - 1].event || ends(i - 1) || day(m) !== day(all[i - 1]))}<button class="by" onclick={() => { messages.close(); openPerson(m.from!); }}><Avatar account={m.from} size={22} /><b translate="no">{m.from.name}</b></button>{/if}
      <div class="msg" class:mine={m.mine} class:end={ends(i)} class:wait={m.state === 'sending'}>
        {#if m.title}
          <div class="body">
          <button class="card" disabled={!m.title.url} onclick={() => { messages.close(); app.navigate(m.title!.url); }}>
            <span class="pic">{#if m.title.poster}<Cover src={m.title.poster} />{:else}<Icon name="film" size={20} />{/if}</span>
            <span class="t"><b translate="no">{m.title.name}</b><span class="dim s"><span>{m.title.kind === 'movie' ? 'Movie' : 'Show'}</span>{#if m.title.year}<span translate="no">{m.title.year}</span>{/if}</span></span>
            <Icon name="forward" size={16} />
          </button>
          {#if !m.text}{@render react(m)}{/if}
          </div>
          {#if m.guess}<GuessCard guess={m.guess} mine={m.mine} {name} title={m.title} />{/if}
          {#if m.party}<span class="party"><Icon name="people" size={16} />{m.party.open ? 'Watch party' : 'This watch party is over'}{#if m.party.open}<button class="btn primary small" onclick={() => { messages.close(); void joinParty(m.party!.id); }}>Join</button>{/if}</span>{/if}
        {/if}
        {#if m.swipe}<span class="party"><Icon name="heart" size={16} />{m.swipe.open ? 'Find something to watch together' : 'This round is over'}{#if m.swipe.open}<button class="btn primary small" onclick={() => { messages.close(); void swiping.join(m.swipe!.id); }}>Swipe</button>{/if}</span>{/if}
        {#if m.scene}<SceneCard scene={m.scene} />{/if}
        {#if (m.text && !(m.scene && social.covered(m.scene))) || m.gif}
          <div class="body">
            {#if m.gif}<button class="gif" aria-expanded={tapped === m.id} onclick={() => tap(m.id)} style:width="{Math.round(Math.min(250, (210 * m.gif.w) / m.gif.h))}px" style:aspect-ratio="{m.gif.w} / {m.gif.h}"><img src={m.gif.url} alt={m.gif.title || 'GIF'} referrerpolicy="no-referrer" translate="no" /></button>
            {:else}<button class="say" translate="no" aria-expanded={tapped === m.id} onclick={() => tap(m.id)}>{m.text}</button>{/if}
            {@render react(m)}
          </div>
        {/if}
        {#if tapped === m.id && may && !m.state}<div transition:fold class="kinds"><HouseRow small onpick={(k) => mark(m, k)} /></div>{/if}
        {#if m.marks?.length}
          <div class="marks" transition:fold>
            {#each m.marks as k (k.kind)}<button class="mark" class:on={k.mine} disabled={!may} onclick={() => mark(m, k.kind)} aria-label={names[k.kind]} title={k.who?.join(', ') || names[k.kind]} aria-pressed={k.mine}><HouseArt kind={k.kind} size={20} />{#if k.count > 1}<span translate="no">{k.count}</span>{/if}</button>{/each}
          </div>
        {/if}
        {#if m.state === 'failed'}<span transition:fold class="dim under"><span>Not sent</span><button onclick={() => retry(m.id)}>Try again</button><button onclick={() => (pending = pending.filter((x) => x.id !== m.id))}>Delete</button></span>
        {:else if ends(i) || tapped === m.id}<span transition:fold class="dim under"><span translate="no">{clock(new Date(m.at))}</span>{#if m.mine && !m.state && (tapped === m.id || !(m.text || m.gif))}<button onclick={() => drop(m)}>Delete</button>{/if}</span>{/if}
      </div>
      {/if}
    {/each}
  </div>

  {#if may}
    <form onsubmit={send}>
      {#if item}
        <div transition:fold class="picked"><span class="pic">{#if item.poster}<Cover src={item.poster} />{/if}</span><b translate="no">{item.title}</b><button type="button" class="btn round ghost" onclick={() => { item = null; guess = 0; }} aria-label="Remove"><Icon name="x" size={17} /></button></div>
        {#if ahead}<div transition:fold class="guessing"><GuessRow {name} {ahead} ask bind:value={guess} /></div>{/if}
      {/if}
      <div class="row">
        <button type="button" class="btn round ghost" onclick={() => (picking = true)} aria-label="Add a movie or show" title="Add a movie or show"><Icon name="film" size={20} /></button>
        <button type="button" class="btn round ghost" onclick={() => (partying = true)} aria-label="Watch together" title="Watch together"><Icon name="people" size={20} /></button>
        <div class="box">
          <textarea bind:this={field} rows="1" maxlength="2000" placeholder="Write a message" aria-label="Write a message" bind:value={text} use:fit={text} onkeydown={key}></textarea>
          {#if gifs.key && !text.trim() && !item}<button type="button" transition:fold class="gifb" class:on={giffing} onclick={() => (giffing = !giffing)} aria-expanded={giffing} aria-label="GIFs" translate="no">GIF</button>{/if}
          {#if text.trim() || item}<button transition:fold class="send" aria-label="Send" title="Send"><Icon name="send" size={17} /></button>{/if}
        </div>
      </div>
    </form>
  {:else}
    <p in:appear class="dim note">You can write to each other once you follow each other.</p>
  {/if}
  {#await show then Show}{#if Show}<div class="air"><Show bus={air} shaken={() => box} /></div>{/if}{/await}
</div>
<TitlePicker open={picking} title="Send a movie or show" onclose={() => (picking = false)} onpick={(p) => { item = { id: p.id, title: p.title, kind: p.kind, year: p.year, poster: p.poster }; guess = 0; picking = false; field?.focus({ preventScroll: true }); }} />
<TitlePicker open={partying} title="Watch together" party={others} group={group ? who : undefined} onswipe={messages.close} onclose={() => (partying = false)} onpick={(p, to) => { partying = false; if (p.item) { messages.close(); app.partying = { item: p.item, to, group: group ? { id: who, name: met!.name } : undefined }; } }} />

<style>
  .event { flex: none; align-self: center; max-width: 90%; margin: 4px 0; font-size: 13px; line-height: 1.4; text-align: center; overflow-wrap: anywhere; }
  .by { flex: none; align-self: flex-start; display: flex; align-items: center; gap: 7px; min-height: 28px; margin-top: 4px; font-size: 13px; color: var(--dim); }
  .by b { font-weight: 650; }
  .party { display: flex; align-items: center; gap: 8px; min-height: 40px; padding: 0 4px; font-size: 14px; color: var(--dim); }
  .party .btn { min-height: 36px; padding: 0 16px; margin-left: 4px; }
  .body { position: relative; display: flex; align-items: center; gap: 4px; max-width: 100%; }
  .mine .body { flex-direction: row-reverse; }
  .body > :first-child { min-width: 0; }
  .gif { flex: 0 1 auto; display: block; padding: 0; border-radius: min(16px, calc(var(--radius) * 1.5)); overflow: hidden; background: var(--panel-hi); }
  .gif img { display: block; width: 100%; height: 100%; object-fit: cover; }
  .add { flex: none; display: grid; place-items: center; width: 30px; height: 30px; border-radius: 50%; color: var(--dim); opacity: 0.55; transition: opacity 0.15s, color 0.15s; }
  @media (hover: hover) { .add { opacity: 0; } .msg:hover .add, .add:focus-visible { opacity: 0.8; } .add:hover { opacity: 1; color: var(--text); } }
  /* On a phone your own are tapped instead, which leaves the room to the words. */
  @media (hover: none) { .mine .add { display: none; } }
  .add.on { opacity: 1; color: var(--accent-text); }
  .kinds { width: 236px; max-width: 100%; }
  .marks { display: flex; flex-wrap: wrap; gap: 5px; padding: 1px 0 3px; }
  .mark { display: flex; align-items: center; gap: 5px; height: 29px; padding: 0 8px; border-radius: 15px; background: var(--panel-hi); border: 1px solid transparent; font-size: 13px; font-weight: 650; }
  .mark.on { border-color: var(--accent); }
  .gifb { flex: none; align-self: center; height: 28px; margin-right: 8px; padding: 0 9px; border-radius: 8px; font-size: 12.5px; font-weight: 800; letter-spacing: 0.04em; color: var(--dim); border: 1.5px solid currentColor; }
  .gifb.on, .gifb:hover { color: var(--accent-text); }
  /* Out to the edges of the pop-up or sheet around it. */
  .air { position: absolute; inset: -4px -14px -14px; overflow: hidden; border-radius: 0 0 var(--radius-lg) var(--radius-lg); pointer-events: none; }
  .log.away { display: none; }
  .chat { position: relative; display: flex; flex-direction: column; height: min(600px, calc(85dvh - 120px)); }
  .log { flex: 1; min-height: 0; overflow-y: auto; overscroll-behavior: contain; display: flex; flex-direction: column; gap: 3px; margin: 0 -6px; padding: 0 6px 10px; }
  .log > :global(:first-child) { margin-top: auto; }
  .early { align-self: center; flex: none; }
  .note { margin: 14px auto; max-width: 34ch; text-align: center; line-height: 1.45; font-size: 14.5px; }
  .day { flex: none; align-self: center; padding: 12px 0 6px; font-size: 12.5px; font-weight: 600; }
  .msg { flex: none; align-self: flex-start; max-width: 82%; display: flex; flex-direction: column; align-items: flex-start; gap: 3px; }
  .msg.end { margin-bottom: 8px; }
  .mine { align-self: flex-end; align-items: flex-end; }
  /* Only when it takes a while. */
  .wait { animation: wait 0.3s 0.6s forwards; }
  @keyframes wait { to { opacity: 0.55; } }
  .say { max-width: 100%; padding: 8px 13px; border-radius: min(18px, calc(var(--radius) * 1.8)); background: var(--panel-hi); text-align: left; font-size: 15.5px; line-height: 1.4; white-space: pre-wrap; overflow-wrap: anywhere; user-select: text; -webkit-user-select: text; }
  .mine .say { background: var(--accent); color: var(--on-accent); }
  .card { display: flex; align-items: center; gap: 12px; width: 270px; max-width: 100%; padding: 8px 10px 8px 8px; border-radius: min(18px, calc(var(--radius) * 1.4)); background: rgba(var(--text-rgb), 0.05); border: 1px solid var(--line); text-align: left; }
  @media (hover: hover) { .card:hover { background: rgba(var(--text-rgb), 0.1); } }
  .pic { flex: none; display: grid; grid-template: 100% / 100%; place-items: center; color: var(--dim); width: 52px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .t { flex: 1; min-width: 0; display: grid; gap: 3px; }
  .t b { font-size: 15px; font-weight: 650; line-height: 1.25; overflow-wrap: anywhere; }
  .s { font-size: 13px; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  .under { display: flex; align-items: center; gap: 12px; padding: 0 6px; font-size: 12px; }
  .under button { min-height: 30px; padding: 0 2px; color: var(--accent-text); font-weight: 600; font-size: 13px; }
  form { flex: none; padding-top: 8px; border-top: 1px solid var(--line); }
  .picked { display: flex; align-items: center; gap: 10px; padding-bottom: 8px; }
  .guessing { padding-bottom: 6px; }
  .picked .pic { width: 30px; border-radius: 4px; }
  .picked b { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 14.5px; font-weight: 600; }
  .row { display: flex; align-items: flex-end; gap: 6px; }
  .row > .btn { flex: none; margin-left: -6px; }
  .box { flex: 1; min-width: 0; display: flex; align-items: flex-end; min-height: 42px; border-radius: min(21px, calc(var(--radius) * 2.1)); background: var(--panel-hi); border: 1px solid transparent; transition: border-color 0.2s; }
  .box:focus-within { border-color: var(--accent); }
  textarea { flex: 1; min-width: 0; height: 40px; padding: 9px 15px; border: 0; background: none; outline: none; font: inherit; font-size: 16px; line-height: 22px; color: inherit; resize: none; }
  textarea::placeholder { color: var(--dim); }
  .send { flex: none; display: grid; place-items: center; width: 34px; height: 34px; margin: 3px; border-radius: min(17px, calc(var(--radius) * 1.7)); background: var(--accent); color: var(--on-accent); }
  @media (hover: none) { .send { position: relative; } .send::after { content: ''; position: absolute; inset: -6px; } }
</style>
