<script lang="ts">
  // An actor or director: who they are, and their films and shows (the best known first).
  import { flow, fold, grow } from '../lib/motion';
  import { untrack } from 'svelte';
  import type { api } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import Poster from '../components/Poster.svelte';
  import Icon from '../components/Icon.svelte';
  import { app } from '../lib/store.svelte';

  let { id }: { id: string } = $props();
  type Known = Awaited<ReturnType<typeof api.person>>;
  let person = $state.raw<Known | null>(untrack(() => peek<Known>(paths.person(id)) ?? null));
  let error = $state('');
  let full = $state(false);
  $effect(() => {
    void app.dirty;
    const path = paths.person(id);
    fresh<Known>(path).then((r) => { if (r && path === paths.person(id)) { person = r.data; error = ''; } }).catch((e) => (error = e.message));
  });
</script>

<div class="top"><button class="btn round ghost" onclick={() => { app.back('/search'); }} aria-label="Back"><Icon name="back" /></button></div>
{#if error && !person}<p transition:fold class="dim msg">{error}</p>{/if}
{#if person}
  <header transition:fold>
    {#if person.photo}<img transition:fold src={person.photo} alt="" />{/if}
    <div>
      <h1 class="label" translate="no">{person.name}</h1>
      {#if person.bio}
        <p transition:fold class="bio" class:full use:grow>{person.bio}</p>
        {#if person.bio.length > 260}<button transition:fold class="more" onclick={() => (full = !full)}>{full ? 'Less' : 'More'}</button>{/if}
      {/if}
    </div>
  </header>
  <div transition:fold class="grid" use:flow>
    {#each person.items as item, i (item.id)}<Poster {item} />{/each}
  </div>
{/if}

<style>
  .top { padding: calc(12px + var(--safe-top)) var(--gutter) 4px; }
  header { display: flex; gap: 20px; padding: 6px var(--gutter) 26px; align-items: flex-start; }
  img { flex: none; width: clamp(96px, 20vw, 160px); aspect-ratio: 2/3; object-fit: cover; border-radius: var(--radius); }
  h1 { margin: 0 0 8px; font-size: clamp(24px, 4.4vw, 38px); line-height: 1.1; }
  .bio { margin: 0; max-width: 70ch; line-height: 1.5; font-size: 15px; white-space: pre-line; }
  .bio:not(.full) { display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  .more { min-height: 40px; color: var(--accent-text); font-weight: 600; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(110px, 1fr)); gap: 18px 12px; padding: 0 var(--gutter) 30px; }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); }
  }
  .msg { padding: 0 var(--gutter); }
</style>
