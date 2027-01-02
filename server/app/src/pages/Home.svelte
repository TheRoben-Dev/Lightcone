<script lang="ts">
  import { api, type Row as RowT, type Item } from '../lib/api';
  import Row from '../components/Row.svelte';
  import Hero from '../components/Hero.svelte';
  import WatchingNow from '../components/WatchingNow.svelte';
  import Usher from '../components/Usher.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { fresh, paths, peek } from '../lib/cache';

  let rows = $state.raw<RowT[] | null>(peek<RowT[]>(paths.home) ?? null);
  let error = $state('');

  async function load() {
    try {
      const r = await fresh<RowT[]>(paths.home);
      if (r) rows = r.data;
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  $effect(() => {
    void app.dirty;
    load();
  });

  const hero = $derived.by((): Item | null => {
    if (!rows) return null;
    const cont = rows.find((r) => r.id === 'continue' || r.id === 'upnext');
    return cont?.items[0] ?? rows.find((r) => r.items.length)?.items[0] ?? null;
  });
  const heroResume = $derived(!!rows?.find((r) => (r.id === 'continue' || r.id === 'upnext') && r.items[0]?.id === hero?.id));

  async function surprise() {
    try {
      const it = await api.surprise();
      app.navigate(itemPath(it.id));
    } catch {
      app.notify('Nothing unwatched to pick from yet.');
    }
  }
</script>

<PageHeader title="Home">
  {#snippet actions()}
    <button class="btn ghost" onclick={surprise} aria-label="Surprise me"><Icon name="shuffle" size={20} />{#if app.size !== 'compact'}<span>Surprise me</span>{/if}</button>
  {/snippet}
</PageHeader>

{#if error && !rows}
  <p class="msg dim">{error}</p>
{:else if !rows}
  <div class="skel">
    <div class="skeleton hero-s chamfer"></div>
    {#each [0, 1] as _}
      <div class="skeleton line"></div>
      <div class="tiles">{#each [0, 1, 2, 3, 4, 5] as __}<div class="skeleton t chamfer"></div>{/each}</div>
    {/each}
  </div>
{:else}
  {#if hero}<Hero item={hero} resume={heroResume} />{/if}
  <WatchingNow />
  {#if app.settings?.usherPick !== false}<Usher />{/if}
  {#each rows as r (r.id)}
    <Row title={r.title} items={r.items} wide={r.wide} />
  {/each}
  {#if rows.every((r) => !r.items.length)}
    <div class="empty panel">
      <h2 class="label">Your library is empty</h2>
      <p class="dim">Sign in to Plex or add a Jellyfin server to fill it.</p>
      <button class="btn primary" onclick={() => app.navigate('/settings/sources')}>Add a server</button>
    </div>
  {/if}
{/if}

<style>
  .msg {
    padding: 0 var(--gutter);
  }
  .skel {
    padding: 0 var(--gutter);
  }
  .hero-s {
    height: min(46vh, 420px);
    border-radius: var(--radius-lg);
    margin-bottom: 26px;
  }
  .line {
    width: 160px;
    height: 20px;
    border-radius: 6px;
    margin-bottom: 12px;
  }
  .tiles {
    display: flex;
    gap: 12px;
    overflow: hidden;
    margin-bottom: 26px;
  }
  .t {
    flex: 0 0 130px;
    aspect-ratio: 2/3;
    border-radius: var(--radius);
  }
  .empty {
    margin: 10px var(--gutter);
    padding: 28px;
    text-align: center;
  }
  .empty h2 {
    margin: 0 0 6px;
  }
</style>
