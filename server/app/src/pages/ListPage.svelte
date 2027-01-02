<script lang="ts">
  // One shared list: what is in it, who added what, and following or adding to it.
  import { untrack } from 'svelte';
  import { api, type Item } from '../lib/api';
  import { fresh, peek } from '../lib/cache';
  import { app, itemPath } from '../lib/store.svelte';
  import { listsApi, openPerson, socialPaths, type ListTitle, type SharedList } from '../lib/social.svelte';
  import { copyText, ago } from '../lib/clips.svelte';
  import { playList } from '../lib/actions';
  import { appear, flow, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import Avatar from '../components/Avatar.svelte';
  import Cover from '../components/Cover.svelte';
  import Icon from '../components/Icon.svelte';
  import ListSheet from '../components/ListSheet.svelte';
  import Sheet from '../components/Sheet.svelte';
  import TitlePicker from '../components/TitlePicker.svelte';

  let { id }: { id: string } = $props();
  // svelte-ignore state_referenced_locally
  const path = socialPaths.list(id);
  let list = $state.raw<SharedList | null>(peek<SharedList>(path) ?? null);
  let error = $state('');
  let editing = $state(false);
  let adding = $state(false);
  let leaving = $state(false);
  let busy = $state(false);
  $effect(() => {
    void app.dirty;
    untrack(() => fresh<SharedList>(path).then((r) => { if (r) { list = r.data; error = ''; } }).catch((e) => { error = (e as Error).message; list = null; }));
  });
  const first = $derived(list?.titles?.find((t) => t.item?.playable)?.item ?? null);

  async function run(f: () => Promise<SharedList>, say?: string) {
    if (busy) return;
    busy = true;
    try {
      list = await f();
      if (say) app.notify(say, 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  const drop = (t: ListTitle) => run(() => listsApi.put(id, t.itemId, false));
  async function play() {
    try {
      const next = await api.next({ list: 'shared:' + id });
      if (next) playList({ id: 'shared:' + id } as Item, next);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function link() {
    const url = location.origin + location.pathname;
    app.notify((await copyText(url)) ? 'Link copied. It opens for anyone who can see your page.' : url, 'good');
  }
  async function stop() {
    if (!confirm(`Stop adding to ${list!.name}?`)) return;
    try {
      await listsApi.leave(id);
      app.dirty++;
      app.back('/social');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function remove(keep: boolean) {
    leaving = false;
    try {
      await listsApi.remove(id, keep);
      app.dirty++;
      app.notify(keep ? 'It’s a collection of your own again' : 'List deleted', 'good');
      app.back('/social');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<div class="top"><button class="btn ghost" onclick={() => app.back('/social')}><Icon name="back" />Back</button></div>
{#if error && !list}<div in:appear class="empty"><p>{error}</p><button class="btn" onclick={() => app.navigate('/social', true)}>Go to Social</button></div>
{:else if !list}<div class="wrap"><div class="skeleton ph"></div></div>
{:else}
  <div in:appear class="wrap">
    <header>
      <span class="kicker label">Shared list</span>
      <h1 translate="no">{list.name}</h1>
      {#if list.about}<p class="about" translate="no">{list.about}</p>{/if}
      <div class="by">
        <button class="p" onclick={() => openPerson(list!.by)}><Avatar account={list.by} size={30} /><b translate="no">{list.by.name}</b></button>
        {#if list.helpers.length}<span class="dim">with</span>{#each list.helpers as h (h.id)}<button class="p" onclick={() => openPerson(h)}><Avatar account={h} size={26} /><span translate="no">{h.name}</span></button>{/each}{/if}
        <span class="dim n">{list.count === 1 ? '1 title' : `${list.count} titles`}</span>
        {#if list.followers}<span class="dim">{list.followers === 1 ? '1 follower' : `${list.followers} followers`}</span>{/if}
      </div>
      <div class="acts">
        {#if first}<button transition:fold class="btn primary" onclick={play}><Icon name="play" size={18} />Play</button>{/if}
        {#if list.mayAdd && !tv.on}<button class="btn" class:primary={!first} onclick={() => (adding = true)}><Icon name="plus" size={18} />Add a title</button>{/if}
        {#if !list.mayAdd}<button class="btn" class:on={list.follows} disabled={busy} onclick={() => run(() => listsApi.follow(id, !list!.follows))}><Icon name={list.follows ? 'check' : 'plus'} size={18} />{list.follows ? 'Following' : 'Follow'}</button>{/if}
        {#if !tv.on}
          <button class="btn ghost round" onclick={link} aria-label="Copy link" title="Copy link"><Icon name="link" size={19} /></button>
          {#if list.mine}<button class="btn ghost round" onclick={() => (editing = true)} aria-label="Edit" title="Edit"><Icon name="edit" size={19} /></button>{/if}
          {#if list.mine || app.isAdmin}<button class="btn ghost round" onclick={() => (leaving = true)} aria-label="Delete" title="Delete"><Icon name="trash" size={19} /></button>{/if}
          {#if list.mayAdd && !list.mine}<button class="btn ghost" onclick={stop}>Stop adding</button>{/if}
        {/if}
      </div>
    </header>
    <div class="grid" use:flow>
      {#each list.titles ?? [] as t (t.itemId)}
        <div class="t">
          <button class="open" disabled={!t.page} onclick={() => app.navigate(itemPath(t.page!))} aria-label={t.title} data-raw>
            <span class="pic chamfer" data-tilt>{#if t.poster}<Cover src={t.poster} />{:else}<span translate="no">{t.title}</span>{/if}{#if t.item?.watched}<span class="seen"><Icon name="check" size={14} stroke={2.4} /></span>{/if}</span>
            <span class="nm" translate="no">{t.title}</span>
            <span class="dim s">{#if t.year}<span translate="no">{t.year}</span>{/if}{#if t.by.id !== list.by.id}<span translate="no">{t.by.name}</span>{/if}<span>{ago(t.at)}</span></span>
          </button>
          {#if t.mayRemove && !tv.on}<button class="x" disabled={busy} onclick={() => drop(t)} aria-label={`Take ${t.title} off the list`} title="Take it off the list"><Icon name="x" size={15} stroke={2.2} /></button>{/if}
        </div>
      {/each}
    </div>
    {#if !list.titles?.length}<p in:appear class="dim nothing">{list.mayAdd ? 'Nothing in it yet. Add the first title.' : 'Nothing in it yet.'}</p>{/if}
  </div>
  <ListSheet open={editing} {list} onclose={() => (editing = false)} ondone={(l) => { list = l; editing = false; }} />
  <TitlePicker open={adding} title="Add to the list" onpick={(p) => { adding = false; void run(() => listsApi.put(id, p.id, true)); }} onclose={() => (adding = false)} />
  <Sheet open={leaving} onclose={() => (leaving = false)} title="Delete this list?">
    <div class="ask">
      <p class="dim">{list.mine ? 'It disappears for everyone who follows it. The titles stay in the library.' : 'It disappears for everyone, the person who made it too.'}</p>
      {#if list.mine}<button class="btn" onclick={() => remove(true)}>Keep it as a collection of my own</button>{/if}
      <button class="btn bad" onclick={() => remove(false)}>Delete the list</button>
    </div>
  </Sheet>
{/if}

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 8px; }
  .top .btn { margin-left: -12px; padding: 0 12px; }
  .wrap { max-width: 1680px; margin: 0 auto; padding: 0 var(--gutter) 30px; }
  .ph { height: 40vh; border-radius: var(--radius-lg); }
  .kicker { color: var(--accent-text); font-size: 12.5px; }
  h1 { margin: 2px 0 0; font-size: clamp(27px, 4vw, 42px); font-weight: 800; letter-spacing: -0.02em; line-height: 1.12; overflow-wrap: anywhere; }
  .about { max-width: 760px; margin: 10px 0 0; font-size: 16.5px; line-height: 1.5; overflow-wrap: anywhere; }
  .by { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 12px; margin-top: 12px; font-size: 14.5px; }
  .p { display: inline-flex; align-items: center; gap: 8px; min-height: 40px; }
  @media (hover: hover) { .p:hover { text-decoration: underline; text-underline-offset: 3px; } }
  .acts { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin: 12px 0 24px; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(clamp(104px, 12vw, 158px), 1fr)); gap: 20px 14px; }
  .t { position: relative; min-width: 0; }
  .open { display: grid; gap: 2px; width: 100%; text-align: left; }
  .pic { position: relative; display: grid; place-items: center; aspect-ratio: 2 / 3; margin-bottom: 7px; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); font-weight: 600; font-size: 14px; text-align: center; }
  .seen { position: absolute; left: 7px; bottom: 7px; display: grid; place-items: center; width: 24px; height: 24px; border-radius: 50%; background: rgba(0, 0, 0, 0.7); color: #fff; }
  .nm { font-size: 14.5px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { font-size: 12.5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s > span + span::before { content: '·'; margin: 0 4px; }
  .x { position: absolute; right: 6px; top: 6px; display: grid; place-items: center; width: 32px; height: 32px; border-radius: 50%; background: rgba(0, 0, 0, 0.72); color: #fff; transition: opacity 0.2s; }
  @media (hover: hover) { .x { opacity: 0; } .t:hover .x, .x:focus-visible { opacity: 1; } }
  .nothing { padding: 30px 0; text-align: center; }
  .empty { display: grid; justify-items: center; gap: 14px; padding: 12vh var(--gutter); text-align: center; }
  .ask { display: grid; gap: 10px; }
  .ask p { margin: 0 0 4px; line-height: 1.45; }
  .bad { color: var(--bad); }
</style>
