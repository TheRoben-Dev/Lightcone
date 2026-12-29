<script lang="ts">
  // Collections of your own: tick the ones a title belongs in, or start a new one with it.
  import { api, type MyCollection } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  const item = $derived(app.collecting);
  let mine = $state<MyCollection[] | null>(null);
  let name = $state('');
  let busy = $state(false);
  $effect(() => {
    if (!item) return;
    mine = null;
    name = '';
    api.myCollections(item.id).then((c) => (mine = c)).catch((e) => { mine = []; app.notify(e.message, 'error'); });
  });

  async function toggle(c: MyCollection) {
    if (!item || busy) return;
    busy = true;
    try {
      await api.setInCollection(c.id, item.id, !c.has);
      sound.play('toggle');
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
      sound.play('success');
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
      <button class="opt" role="checkbox" aria-checked={c.has} onclick={() => toggle(c)}>
        <span class="box" class:on={c.has}>{#if c.has}<Icon name="check" size={16} />{/if}</span>
        <span class="n" translate="no">{c.name}</span><span class="dim small">{c.count}</span>
      </button>
    {/each}
    {#if mine && !mine.length}<p class="dim">No collections yet. Give your first one a name.</p>{/if}
  </div>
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
