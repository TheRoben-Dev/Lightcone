<script lang="ts">
  // Collections for everyone: made, filled and sorted by admins. Your own ones are on the titles' pages.
  import { appear, flow, fold } from '../../lib/motion';
  import { get, post, put, del } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import Cover from '../Cover.svelte';
  import Icon from '../Icon.svelte';
  import Sheet from '../Sheet.svelte';
  import TitlePicker, { type Pick } from '../TitlePicker.svelte';

  type Order = 'release' | 'title' | 'custom';
  type Title = { id: string; title: string; year?: number | null; kind: 'movie' | 'show'; poster?: string | null };
  type Set = { id: string; name: string; about?: string | null; order: Order; count: number; open?: string | null; covers: string[]; titles?: Title[] | null };
  let all = $state.raw<Set[] | null>(null);
  let trouble = $state('');
  async function load() {
    try {
      all = await get<Set[]>('/api/admin/collections');
      trouble = '';
    } catch (e) {
      trouble = (e as Error).message;
    }
  }
  void load();
  const orders: [Order, string][] = [['release', 'By year'], ['title', 'By name'], ['custom', 'By hand']];

  let form = $state<{ id?: string; open?: string | null; name: string; about: string; order: Order; titles: Title[] } | null>(null);
  let was = '';
  let busy = $state(false);
  let picking = $state(false);
  async function edit(id: string) {
    try {
      const c = await get<Set>(`/api/admin/collections/${id}`);
      form = { id: c.id, open: c.open, name: c.name, about: c.about ?? '', order: c.order, titles: c.titles ?? [] };
      was = JSON.stringify(form);
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void load();
    }
  }
  function add() {
    form = { name: '', about: '', order: 'release', titles: [] };
    was = JSON.stringify(form);
  }
  // From the collection's own page: /settings/collections?edit=<its address on the site>
  let came = false;
  $effect(() => {
    const at = app.route.name === 'settings' ? app.route.query.get('edit') : null;
    if (came || !at || !all) return;
    came = true;
    const hit = all.find((c) => c.open === at);
    if (hit) void edit(hit.id);
  });
  function close() {
    if (form && JSON.stringify(form) !== was && !confirm('Leave without saving your changes?')) return;
    form = null;
  }

  const sorted = (titles: Title[], order: Order) =>
    order === 'custom' ? titles : [...titles].sort((a, b) => (order === 'release' ? (a.year ?? 9999) - (b.year ?? 9999) : 0) || a.title.localeCompare(b.title));
  function sortBy(order: Order) {
    form!.titles = sorted(form!.titles, order);
    form!.order = order;
  }
  /** Moving a title by hand is asking for your own order. */
  function move(i: number, to: number) {
    const next = [...form!.titles];
    next.splice(to, 0, ...next.splice(i, 1));
    form!.titles = next;
    form!.order = 'custom';
  }
  const drop = (id: string) => (form!.titles = form!.titles.filter((t) => t.id !== id));
  function pick(p: Pick) {
    if (form!.titles.some((t) => t.id === p.id)) return void drop(p.id);
    // The picker also finds what other servers have; this one can't hold that in a collection.
    if (!p.id.startsWith('jellyfin:') || (p.item && p.item.sourceName !== 'Lightcone Server')) return app.notify(`${p.title} isn’t in this server’s own libraries.`, 'error');
    form!.titles = sorted([...form!.titles, { id: p.id, title: p.title, year: p.year, kind: p.kind, poster: p.poster }], form!.order);
  }

  async function run(what: () => Promise<unknown>, done: string) {
    busy = true;
    try {
      await what();
      form = null;
      app.dirty++;
      app.notify(done, 'good');
      await load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  function save(e: Event) {
    e.preventDefault();
    const f = form!;
    const body = { name: f.name.trim(), about: f.about.trim(), order: f.order, titles: f.titles.map((t) => t.id) };
    void run(() => (f.id ? put(`/api/admin/collections/${f.id}`, body) : post('/api/admin/collections', body)), f.id ? 'Saved' : `${body.name} is there for everyone`);
  }
  function remove() {
    const f = form!;
    if (!confirm(`Delete the collection “${f.name}” for everyone? The titles in it stay in the library.`)) return;
    void run(() => del(`/api/admin/collections/${f.id}`), 'Deleted');
  }
</script>

<div class="sp">
  {#if trouble}<p transition:fold class="err">{trouble}</p>{/if}
  <div class="group panel" use:flow>
    <button class="srow" onclick={add}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>New collection</span></span></button>
    {#each all ?? [] as c (c.id)}
      <button class="srow" onclick={() => edit(c.id)}>
        <span class="art">{#if c.covers[0]}<Cover src={c.covers[0]} />{:else}<Icon name="collection" size={18} />{/if}</span>
        <span class="stext"><span translate="no">{c.name}</span><span class="dim small">{c.count === 1 ? '1 title' : `${c.count} titles`} · {orders.find(([id]) => id === c.order)?.[1]}{c.count < 2 ? ' · Shows on the site from 2 titles on' : ''}</span></span>
        <Icon name="forward" size={16} />
      </button>
    {/each}
  </div>
  <p in:appear class="dim small note">Everyone sees these on Movies and Shows. Film series can also get one by themselves: that’s per library, under Libraries › Options. Collections only you see are made on a title’s own page.</p>
</div>

<Sheet open={!!form} onclose={close} wide title={form?.id ? 'Edit collection' : 'New collection'}>
  {#if form}
    <form class="sp edit" onsubmit={save}>
      <label class="field"><span class="dim">Name</span><input class="input" bind:value={form.name} maxlength="80" required /></label>
      <label class="field"><span class="dim">What it’s about</span><textarea class="input" rows="2" maxlength="2000" placeholder="Optional" bind:value={form.about}></textarea></label>
      <div class="bar">
        <div class="seg" role="radiogroup" aria-label="Order">{#each orders as [id, label]}<button type="button" role="radio" aria-checked={form.order === id} class:on={form.order === id} onclick={() => sortBy(id)}>{label}</button>{/each}</div>
        <button type="button" class="btn small" onclick={() => (picking = true)}><Icon name="plus" size={16} />Add titles</button>
      </div>
      <div class="group panel" use:flow>
        {#each form.titles as t, i (t.id)}
          <div class="row">
            <span class="art">{#if t.poster}<Cover src={t.poster} />{:else}<Icon name={t.kind === 'show' ? 'tv' : 'film'} size={18} />{/if}</span>
            <span class="stext"><span class="two" translate="no">{t.title}</span><span class="dim small">{[t.year, t.kind === 'show' ? 'Show' : ''].filter(Boolean).join(' · ')}</span></span>
            <button type="button" class="mv top" disabled={i === 0} onclick={() => move(i, 0)} aria-label={`Move ${t.title} to the top`} title="To the top"><Icon name="send" size={16} /></button>
            <button type="button" class="mv" disabled={i === 0} onclick={() => move(i, i - 1)} aria-label={`Move ${t.title} up`} title="Up"><span class="up"><Icon name="down" size={18} /></span></button>
            <button type="button" class="mv" disabled={i === form.titles.length - 1} onclick={() => move(i, i + 1)} aria-label={`Move ${t.title} down`} title="Down"><Icon name="down" size={18} /></button>
            <button type="button" class="mv" onclick={() => drop(t.id)} aria-label={`Take ${t.title} out`} title="Take it out"><Icon name="x" size={16} /></button>
          </div>
        {/each}
        {#if !form.titles.length}<p class="dim none">Nothing in it yet.</p>{/if}
      </div>
      <div class="btns">
        <button class="btn primary" disabled={busy || !form.name.trim()}>{busy ? 'Saving…' : form.id ? 'Save' : 'Create'}</button>
        {#if form.id}
          {#if form.open}<button type="button" class="btn" onclick={() => { const at = form!.open!; close(); if (!form) app.navigate(`/item/${encodeURIComponent(at)}`); }}><Icon name="collection" size={18} />See it</button>{/if}
          <button type="button" class="btn ghost" disabled={busy} onclick={remove}><Icon name="trash" size={18} />Delete</button>
        {/if}
      </div>
    </form>
  {/if}
</Sheet>
<TitlePicker open={picking} title="Add titles" had={form?.titles.map((t) => t.id)} onpick={pick} onclose={() => (picking = false)} />

<style>
  .note { margin: 0 4px; line-height: 1.45; }
  .art { width: 34px; height: 50px; flex: none; display: grid; place-items: center; border-radius: 5px; overflow: hidden; background: var(--panel-hi); color: var(--accent-text); }
  .edit { display: flex; flex-direction: column; gap: 12px; padding: 0 2px 4px; }
  .edit .group { margin: 0; }
  textarea.input { padding: 11px 14px; line-height: 1.4; resize: vertical; }
  .bar { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; justify-content: space-between; }
  .row { display: flex; align-items: center; gap: 4px; min-height: 64px; padding: 6px 6px 6px 12px; }
  .row .stext { margin-left: 8px; }
  .row .two { white-space: normal; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; line-height: 1.25; }
  .mv { flex: none; width: 38px; height: 42px; display: grid; place-items: center; border-radius: var(--radius); }
  .mv:hover { background: var(--panel-hi); }
  .mv:disabled { opacity: 0.2; }
  .up { display: grid; transform: rotate(180deg); }
  .none { margin: 0; padding: 18px 16px; }
  @media (max-width: 480px) { .top { display: none; } .mv { width: 34px; } }
</style>
