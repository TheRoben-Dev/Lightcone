<script lang="ts">
  // An actor or director: who they are, and their films and shows (the best known first).
  import { api } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import Icon from '../components/Icon.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';

  let { id }: { id: string } = $props();
  let person = $state<Awaited<ReturnType<typeof api.person>> | null>(null);
  let error = $state('');
  let full = $state(false);
  $effect(() => {
    void app.dirty;
    api.person(id).then((p) => (person = p)).catch((e) => (error = e.message));
  });
</script>

<div class="top"><button class="btn round ghost" onclick={() => { sound.play('back'); app.back('/search'); }} aria-label="Back"><Icon name="back" /></button></div>
{#if error}<p class="dim msg">{error}</p>{/if}
{#if person}
  <header>
    {#if person.photo}<img src={person.photo} alt="" />{/if}
    <div>
      <h1 class="label" translate="no">{person.name}</h1>
      {#if person.bio}
        <p class="bio" class:full>{person.bio}</p>
        {#if person.bio.length > 260}<button class="more" onclick={() => (full = !full)}>{full ? 'Less' : 'More'}</button>{/if}
      {/if}
    </div>
  </header>
  <div class="grid">
    {#each person.items as item, i (item.id)}<Poster {item} delay={Math.min(i, 12) * 20} />{/each}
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
