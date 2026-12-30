<script lang="ts">
  // Someone from a title's cast or crew: everything in the library they're in.
  import { appear, fold } from '../lib/motion';
  import { untrack } from 'svelte';
  import type { Item } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { app } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import Icon from '../components/Icon.svelte';
  import Poster from '../components/Poster.svelte';

  let { source, person }: { source: string; person: string } = $props();
  const name = app.route.query.get('name') ?? '';
  const photo = app.route.query.get('photo');
  let items = $state.raw<Item[] | null>(untrack(() => peek<Item[]>(paths.titlesWith(source, person, name)) ?? null));
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<Item[]>(paths.titlesWith(source, person, name)).then((r) => { if (r) items = r.data; error = ''; }).catch((e) => (error = e.message));
  });
</script>

<div class="top">
  <button class="btn round ghost" onclick={() => { app.back(); }} aria-label="Back"><Icon name="back" /></button>
</div>
<header>
  <div class="face" style="--tile: {tileColor(name, app.theme)}">
    {#if photo?.startsWith('/api/img/')}<img in:appear src={photo} alt="" />{:else}<span in:appear translate="no">{name.split(' ').map((w) => w[0]).slice(0, 2).join('')}</span>{/if}
  </div>
  <div>
    <h1 class="label" translate="no">{name}</h1>
    {#if items}<p transition:fold class="dim">{items.length === 1 ? '1 title in your library' : `${items.length} titles in your library`}</p>{/if}
  </div>
</header>
{#if error && !items}
  <p in:appear class="dim msg">{error}</p>
{:else if !items}
  <div in:appear class="grid">{#each Array(6) as _}<div class="skeleton ph chamfer"></div>{/each}</div>
{:else}
  <div in:appear class="grid">{#each items as item, i (item.id)}<Poster {item} />{/each}</div>
{/if}

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 0; }
  header { display: flex; align-items: center; gap: 20px; padding: 10px var(--gutter) 24px; animation: rise 0.5s var(--ease) both; }
  .face { width: clamp(84px, 14vw, 128px); aspect-ratio: 1; flex: none; border-radius: 50%; overflow: hidden; display: grid; place-items: center; background: var(--tile); color: #fff; font-size: 28px; font-weight: 700; }
  .face img { width: 100%; height: 100%; object-fit: cover; }
  h1 { margin: 0; font-size: clamp(26px, 4vw, 40px); }
  p { margin: 6px 0 0; }
  .msg { padding: 0 var(--gutter); }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(calc(110px * var(--poster, 1)), 1fr)); gap: 18px 12px; padding: 0 var(--gutter) 30px; }
  @media (min-width: 600px) { .grid { grid-template-columns: repeat(auto-fill, minmax(calc(140px * var(--poster, 1)), 1fr)); } }
  .ph { aspect-ratio: 2/3; border-radius: var(--radius); }
</style>
