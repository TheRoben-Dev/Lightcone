<script lang="ts">
  // What you and one person wrote, with the box to write in under it. Movies and shows are cards that open.
  import { tick, untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { api, get } from '../lib/api';
  import { fit } from '../lib/actions';
  import { fresh, peek } from '../lib/cache';
  import { clock, locale } from '../lib/i18n.svelte';
  import { messages, messagesApi, type Chat, type Message } from '../lib/messages.svelte';
  import type { By } from '../lib/social.svelte';
  import { appear, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import { joinParty } from '../lib/party.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import TitlePicker from './TitlePicker.svelte';

  let { id, onmet }: { id: string; onmet: (p: By) => void } = $props();
  // svelte-ignore state_referenced_locally
  const who = id, path = messagesApi.path(who);
  const had = peek<Chat>(path);
  let list = $state.raw<Message[]>(had?.messages ?? []);
  let more = $state(had?.more ?? false);
  let may = $state(had?.may ?? true);
  let loaded = $state(!!had);
  let error = $state('');
  let box = $state<HTMLElement>();
  export const log = () => box;
  const toEnd = () => { if (box) box.scrollTop = box.scrollHeight; };
  const atEnd = () => !box || box.scrollHeight - box.scrollTop - box.clientHeight < 80;

  /** Bumped by what you send or delete: an answer asked for before that is out of date. */
  let changes = 0;
  let gone = false;
  async function load() {
    const n = changes;
    try {
      const got = await fresh<Chat>(path);
      if (!got || gone || n !== changes) return;
      const now = got.data, end = atEnd(), first = !loaded;
      // What was read further back stays, as long as it joins up with the latest part.
      const i = now.messages.length ? list.findIndex((m) => m.id === now.messages[0].id) : -1;
      if (i <= 0) more = now.more;
      list = i > 0 ? [...list.slice(0, i), ...now.messages] : now.messages;
      may = now.may;
      loaded = true;
      error = '';
      onmet(now.with);
      see();
      if (end || first) await tick().then(toEnd);
    } catch (e) {
      if (!loaded) error = (e as Error).message;
    }
  }
  let seen = '';
  function see() {
    const last = list.filter((m) => !m.mine).at(-1);
    if (!last || last.id === seen || document.hidden) return;
    seen = last.id;
    messagesApi.see(who, last.at).then(() => messages.refresh()).catch(() => (seen = ''));
  }
  $effect(() => {
    untrack(() => { if (had) onmet(had.with); toEnd(); void load(); });
    const look = () => { if (!document.hidden) void load(); };
    const timer = setInterval(look, 3000);
    document.addEventListener('visibilitychange', look);
    return () => { gone = true; clearInterval(timer); document.removeEventListener('visibilitychange', look); };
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
  $effect(() => { messages.drafts[who] = { text, item }; });
  let picking = $state(false);
  let partying = $state(false);
  let busy = $state(false);
  let field = $state<HTMLTextAreaElement | null>(null);
  $effect(() => { if (loaded && may && !tv.on && matchMedia('(hover: hover)').matches) untrack(() => field?.focus({ preventScroll: true })); });

  async function send(e: Event) {
    e.preventDefault();
    if ((!text.trim() && !item) || busy) return;
    busy = true;
    try {
      const m = await messagesApi.send(who, { text, itemId: item?.id });
      changes++;
      // The same title, sent again before it was read, takes the place of the first.
      list = [...list.filter((x) => x.id !== m.id), m];
      text = '';
      item = null;
      void messages.refresh();
      await tick();
      toEnd();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
      field?.focus({ preventScroll: true });
    }
  }
  function key(e: KeyboardEvent) {
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && matchMedia('(hover: hover)').matches) void send(e);
  }

  /** The message that was tapped: its time shows, and Delete on your own. */
  let tapped = $state('');
  async function drop(m: Message) {
    if (!confirm('Delete this message for both of you?')) return;
    try {
      await messagesApi.remove(who, m.id);
      changes++;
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
    const m = list[i], next = list[i + 1];
    return !next || next.mine !== m.mine || Date.parse(next.at) - Date.parse(m.at) > 5 * 60000;
  };
</script>

<div class="chat">
  <div class="log" bind:this={box} role="log" aria-label="Messages">
    {#if more}<button class="btn ghost early" disabled={fetching} onclick={earlier}>Show earlier</button>{/if}
    {#if error}<p in:appear class="dim note">{error}</p>
    {:else if loaded && !list.length}<p in:appear class="dim note">Nothing here yet. Say hi, or send a movie or show.</p>{/if}
    {#each list as m, i (m.id)}
      {#if day(m) !== day(list[i - 1])}<div class="day dim">{dayName(m)}</div>{/if}
      <div class="msg" class:mine={m.mine} class:end={ends(i)}>
        {#if m.title}
          <button class="card" onclick={() => { messages.close(); app.navigate(m.title!.url); }}>
            <span class="pic">{#if m.title.poster}<Cover src={m.title.poster} />{:else}<Icon name="film" size={20} />{/if}</span>
            <span class="t"><b translate="no">{m.title.name}</b><span class="dim s"><span>{m.title.kind === 'movie' ? 'Movie' : 'Show'}</span>{#if m.title.year}<span translate="no">{m.title.year}</span>{/if}</span></span>
            <Icon name="forward" size={16} />
          </button>
          {#if m.party}<span class="party"><Icon name="people" size={16} />{m.party.open ? 'Watch party' : 'This watch party is over'}{#if m.party.open}<button class="btn primary small" onclick={() => { messages.close(); void joinParty(m.party!.id); }}>Join</button>{/if}</span>{/if}
        {/if}
        {#if m.text}<button class="say" translate="no" aria-expanded={tapped === m.id} onclick={() => (tapped = tapped === m.id ? '' : m.id)}>{m.text}</button>{/if}
        {#if ends(i) || tapped === m.id}<span transition:fold class="dim under"><span translate="no">{clock(new Date(m.at))}</span>{#if m.mine && (tapped === m.id || !m.text)}<button onclick={() => drop(m)}>Delete</button>{/if}</span>{/if}
      </div>
    {/each}
  </div>

  {#if may}
    <form onsubmit={send}>
      {#if item}
        <div transition:fold class="picked"><span class="pic">{#if item.poster}<Cover src={item.poster} />{/if}</span><b translate="no">{item.title}</b><button type="button" class="btn round ghost" onclick={() => (item = null)} aria-label="Remove"><Icon name="x" size={17} /></button></div>
      {/if}
      <div class="row">
        <button type="button" class="btn round ghost" onclick={() => (picking = true)} aria-label="Add a movie or show" title="Add a movie or show"><Icon name="film" size={20} /></button>
        <button type="button" class="btn round ghost" onclick={() => (partying = true)} aria-label="Watch together" title="Watch together"><Icon name="people" size={20} /></button>
        <div class="box">
          <textarea bind:this={field} rows="1" maxlength="2000" placeholder="Write a message" aria-label="Write a message" bind:value={text} use:fit={text} onkeydown={key}></textarea>
          {#if text.trim() || item}<button transition:fold class="send" disabled={busy} aria-label="Send" title="Send"><Icon name="send" size={17} /></button>{/if}
        </div>
      </div>
    </form>
  {:else}
    <p in:appear class="dim note">You can write to each other once you follow each other.</p>
  {/if}
</div>
<TitlePicker open={picking} title="Send a movie or show" onclose={() => (picking = false)} onpick={(p) => { item = { id: p.id, title: p.title, poster: p.poster }; picking = false; field?.focus({ preventScroll: true }); }} />
<TitlePicker open={partying} title="Watch together" onclose={() => (partying = false)} onpick={(p) => { partying = false; if (p.item) { messages.close(); app.partying = { item: p.item, to: [who] }; } else void api.item(p.id).then((r) => { messages.close(); app.partying = { item: r.item, to: [who] }; }).catch((e) => app.notify((e as Error).message, 'error')); }} />

<style>
  .party { display: flex; align-items: center; gap: 8px; min-height: 40px; padding: 0 4px; font-size: 14px; color: var(--dim); }
  .party .btn { min-height: 36px; padding: 0 16px; margin-left: 4px; }
  .chat { display: flex; flex-direction: column; height: min(600px, calc(85dvh - 120px)); }
  .log { flex: 1; min-height: 0; overflow-y: auto; overscroll-behavior: contain; display: flex; flex-direction: column; gap: 3px; margin: 0 -6px; padding: 0 6px 10px; }
  .log > :global(:first-child) { margin-top: auto; }
  .early { align-self: center; flex: none; }
  .note { margin: 14px auto; max-width: 34ch; text-align: center; line-height: 1.45; font-size: 14.5px; }
  .day { flex: none; align-self: center; padding: 12px 0 6px; font-size: 12.5px; font-weight: 600; }
  .msg { flex: none; align-self: flex-start; max-width: 82%; display: flex; flex-direction: column; align-items: flex-start; gap: 3px; }
  .msg.end { margin-bottom: 8px; }
  .mine { align-self: flex-end; align-items: flex-end; }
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
  .picked .pic { width: 30px; border-radius: 4px; }
  .picked b { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 14.5px; font-weight: 600; }
  .row { display: flex; align-items: flex-end; gap: 6px; }
  .row > .btn { flex: none; margin-left: -6px; }
  .box { flex: 1; min-width: 0; display: flex; align-items: flex-end; min-height: 42px; border-radius: min(21px, calc(var(--radius) * 2.1)); background: var(--panel-hi); border: 1px solid transparent; transition: border-color 0.2s; }
  .box:focus-within { border-color: var(--accent); }
  textarea { flex: 1; min-width: 0; height: 40px; padding: 9px 15px; border: 0; background: none; outline: none; font: inherit; font-size: 16px; line-height: 22px; color: inherit; resize: none; }
  textarea::placeholder { color: var(--dim); }
  .send { flex: none; display: grid; place-items: center; width: 34px; height: 34px; margin: 3px; border-radius: min(17px, calc(var(--radius) * 1.7)); background: var(--accent); color: var(--on-accent); }
  .send:disabled { opacity: 0.45; }
  @media (hover: none) { .send { position: relative; } .send::after { content: ''; position: absolute; inset: -6px; } }
</style>
