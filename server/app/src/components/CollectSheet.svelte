<script lang="ts">
  // Collections of your own: tick the ones a title belongs in, or start a new one with it.
  import { fold } from '../lib/motion';
  import { api, post, type MyCollection } from '../lib/api';
  import { get } from '../lib/api';
  import { listsApi, socialPaths, type SharedList } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import { app } from '../lib/store.svelte';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  const item = $derived(app.collecting);
  let mine = $state<MyCollection[] | null>(null);
  let name = $state('');
  let busy = $state(false);
  // Lists shared with friends that you may add to.
  let shared = $state.raw<SharedList[]>([]);
  let inList = $state.raw<Record<string, boolean>>({});
  async function add(l: SharedList) {
    if (!item || busy) return;
    busy = true;
    try {
      await listsApi.put(l.id, item.id, true);
      inList = { ...inList, [l.id]: true };
      app.notify(`Added to ${l.name}`, 'good');
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  // Admins: the ones everyone sees.
  type Common = { id: string; name: string; count: number; has: boolean };
  let common = $state.raw<Common[]>([]);
  async function put(c: Common) {
    if (!item || busy) return;
    busy = true;
    try {
      await post(`/api/admin/collections/${c.id}/titles`, { id: item.id, on: !c.has });
      common = common.map((x) => (x.id === c.id ? { ...x, has: !c.has, count: x.count + (c.has ? -1 : 1) } : x));
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  $effect(() => {
    if (!item) return;
    common = [];
    if (app.isAdmin && item.sourceName === 'Lightcone Server') get<Common[]>(`/api/admin/collections?item=${encodeURIComponent(item.id)}`).then((l) => (common = l)).catch(() => {});
    inList = {};
    if (!tv.on) get<SharedList[]>(socialPaths.lists()).then((l) => (shared = l.filter((x) => x.mayAdd))).catch(() => {});
    mine = null;
    name = '';
    api.myCollections(item.id).then((c) => (mine = c)).catch((e) => { mine = []; app.notify(e.message, 'error'); });
  });

  async function toggle(c: MyCollection) {
    if (!item || busy) return;
    busy = true;
    try {
      await api.setInCollection(c.id, item.id, !c.has);
      mine = mine!.map((x) => (x.id === c.id ? { ...x, has: !c.has, count: x.count + (c.has ? -1 : 1) } : x));
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function create(e: Event) {
    e.preventDefault();
    if (!item || busy || !name.trim()) return;
    busy = true;
    try {
      const c = await api.createCollection(name, item.id);
      mine = [...(mine ?? []), { ...c, count: 1, has: true }];
      name = '';
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={!!item} onclose={() => (app.collecting = null)} title="Your collections">
  <div class="list">
    {#each mine ?? [] as c (c.id)}
      <button transition:fold class="opt" role="checkbox" aria-checked={c.has} onclick={() => toggle(c)}>
        <span class="box" class:on={c.has}>{#if c.has}<Icon name="check" size={16} />{/if}</span>
        <span class="n" translate="no">{c.name}</span><span class="dim small">{c.count}</span>
      </button>
    {/each}
    {#if mine && !mine.length}<p transition:fold class="dim">No collections yet. Give your first one a name.</p>{/if}
  </div>
  {#if common.length}
    <h3 class="dim">For everyone</h3>
    <div class="list">
      {#each common as c (c.id)}<button class="opt" role="checkbox" aria-checked={c.has} disabled={busy} onclick={() => put(c)}><span class="box" class:on={c.has}>{#if c.has}<Icon name="check" size={16} />{/if}</span><span class="n" translate="no">{c.name}</span><span class="dim small">{c.count}</span></button>{/each}
    </div>
  {/if}
  {#if shared.length}
    <h3 class="dim">Shared lists</h3>
    <div class="list">
      {#each shared as l (l.id)}<button class="opt" disabled={inList[l.id]} onclick={() => add(l)}><span class="box" class:on={inList[l.id]}><Icon name={inList[l.id] ? 'check' : 'plus'} size={16} /></span><span class="n" translate="no">{l.name}</span><span class="dim small" translate="no">{l.mine ? '' : l.by.name}</span></button>{/each}
    </div>
  {/if}
  <form onsubmit={create}>
    <input class="input" placeholder="New collection" bind:value={name} maxlength="80" />
    <button class="btn primary" disabled={busy || !name.trim()}>Create</button>
  </form>
</Sheet>

<style>
  .list { display: flex; flex-direction: column; gap: 2px; margin-bottom: 12px; }
  .opt { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 12px; border-radius: var(--radius); text-align: left; }
  .opt:hover { background: var(--panel-hi); }
  .box { width: 24px; height: 24px; flex: none; display: grid; place-items: center; border-radius: 6px; border: 2px solid var(--line); }
  .box.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); }
  .n { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .small { font-size: 13px; }
  form { display: flex; gap: 10px; }
  form .btn { flex: none; }
</style>
