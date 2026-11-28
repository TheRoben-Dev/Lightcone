<script lang="ts">
  import { api, type Item } from '../lib/api';
  import Poster from '../components/Poster.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';

  let q = $state('');
  let results = $state<Item[]>([]);
  let searched = $state(false);
  let timer = 0;
  let input: HTMLInputElement;

  $effect(() => {
    const query = q.trim();
    clearTimeout(timer);
    if (!query) {
      results = [];
      searched = false;
      return;
    }
    timer = window.setTimeout(async () => {
      results = await api.search(query);
      searched = true;
    }, 180);
  });
  $effect(() => {
    // Focus without scrolling the page up under the keyboard.
    setTimeout(() => input?.focus({ preventScroll: true }), 350);
  });
</script>

<PageHeader title="Search" />
<div class="box">
  <span class="icon"><Icon name="search" size={20} /></span>
  <input bind:this={input} class="input" type="search" placeholder="Movies, shows, people…" bind:value={q} enterkeyhint="search" autocomplete="off" autocapitalize="off" spellcheck="false" />
  {#if q}<button class="clear" onclick={() => (q = '')} aria-label="Clear"><Icon name="x" size={18} /></button>{/if}
</div>
{#if results.length}
  <div class="grid">
    {#each results as item, i (item.id)}<Poster {item} delay={Math.min(i, 12) * 20} />{/each}
  </div>
{:else if searched}
  <p class="dim msg">Nothing matches “{q}”.</p>
{/if}

<style>
  .box {
    position: relative;
    margin: 0 var(--gutter) 18px;
    max-width: 640px;
  }
  .icon {
    position: absolute;
    left: 14px;
    top: 50%;
    translate: 0 -50%;
    color: var(--dim);
    display: flex;
  }
  .input {
    padding-left: 44px;
    padding-right: 44px;
    border-radius: 999px;
    min-height: 50px;
  }
  .clear {
    position: absolute;
    right: 8px;
    top: 50%;
    translate: 0 -50%;
    width: 36px;
    height: 36px;
    display: grid;
    place-items: center;
    color: var(--dim);
  }
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(110px, 1fr));
    gap: 18px 12px;
    padding: 0 var(--gutter) 30px;
  }
  @media (min-width: 600px) {
    .grid { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); }
  }
  .msg { padding: 0 var(--gutter); }
</style>
