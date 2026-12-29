<script lang="ts">
  // Actors and directors a search found; each opens their films and shows.
  import type { Person } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import { sound } from '../lib/sound';

  let { title, people }: { title: string; people: Person[] } = $props();
</script>

<section>
  <h2 class="label">{title}</h2>
  <div class="scroll-x people">
    {#each people as p (p.key)}
      <button class="person" onclick={() => { sound.play('confirm'); app.navigate('/person/' + p.key.split(':')[2]); }}>
        <span class="face" style="--tile: {tileColor(p.name, app.theme)}">
          {#if p.photo}<img src={p.photo} alt="" loading="lazy" />{:else}{p.name.split(' ').map((w) => w[0]).slice(0, 2).join('')}{/if}
        </span>
        <span class="name" translate="no">{p.name}</span>
        <span class="role dim">{p.role ?? ''}</span>
      </button>
    {/each}
  </div>
</section>

<style>
  section { margin-bottom: 26px; }
  h2 { margin: 0 0 10px; padding: 0 var(--gutter); font-size: 19px; }
  .people { display: flex; gap: 14px; padding: 2px var(--gutter) 6px; }
  .person { flex: 0 0 92px; display: flex; flex-direction: column; align-items: center; text-align: center; gap: 2px; }
  .face {
    width: 80px;
    height: 80px;
    border-radius: 50%;
    overflow: hidden;
    background: var(--tile);
    display: grid;
    place-items: center;
    font-weight: 700;
    color: #fff;
    margin-bottom: 6px;
  }
  .face img { width: 100%; height: 100%; object-fit: cover; }
  .name { font-size: 13px; font-weight: 600; line-height: 1.2; }
  .role { font-size: 12px; line-height: 1.2; }
</style>
