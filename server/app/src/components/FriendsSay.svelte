<script lang="ts">
  // On a title's page: the stars and words of the people you follow.
  import { ago } from '../lib/clips.svelte';
  import { app } from '../lib/store.svelte';
  import { openPerson, type About } from '../lib/social.svelte';
  import { flow } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Covered from './Covered.svelte';
  import Icon from './Icon.svelte';
  import Stars from './Stars.svelte';

  let { about }: { about: About } = $props();
</script>

<section>
  <h2 class="label">From people you follow</h2>
  <div class="cards" use:flow>
    {#each about.reviews as r (r.id)}
      <article class="card panel">
        <header>
          <button class="who" onclick={() => openPerson(r.by)}><Avatar account={r.by} size={38} /><span class="n"><b translate="no">{r.by.name}</b><span class="dim sub">{#if r.season != null}<span>{r.seasonTitle}</span>{/if}<span>{ago(r.added)}</span></span></span></button>
          {#if r.points}<Stars value={r.points} size={17} />{/if}
        </header>
        {#if r.text}<Covered review={r}><p translate="no">{r.text}</p></Covered>{/if}
        <button class="more dim" onclick={() => app.navigate('/social/review/' + r.id)}>
          <span>{r.text ? 'Open the review' : 'Open'}</span>{#if r.likes}<span class="c"><Icon name="heart-fill" size={13} />{r.likes}</span>{/if}{#if r.comments}<span class="c"><Icon name="comment" size={14} />{r.comments}</span>{/if}
        </button>
      </article>
    {/each}
  </div>
</section>

<style>
  section { margin-bottom: 28px; padding: 0 var(--gutter); }
  h2 { margin: 0 0 10px; font-size: 19px; }
  .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 320px), 1fr)); gap: 12px; align-items: start; }
  .card { display: grid; gap: 10px; padding: 12px 16px 8px; border-radius: var(--radius-lg); min-width: 0; }
  header { display: flex; align-items: center; gap: 10px; }
  .who { flex: 1; min-width: 0; display: flex; align-items: center; gap: 10px; text-align: left; }
  .n { min-width: 0; display: grid; font-size: 15px; }
  .n b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 650; }
  .sub > span + span::before { content: '·'; margin: 0 5px; }
  .n .dim { font-size: 13px; }
  p { margin: 0; font-size: 15px; line-height: 1.5; white-space: pre-wrap; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 6; line-clamp: 6; -webkit-box-orient: vertical; overflow: hidden; }
  .more { display: flex; align-items: center; gap: 12px; min-height: 36px; font-size: 13.5px; font-weight: 600; text-align: left; }
  .c { display: inline-flex; align-items: center; gap: 4px; font-weight: 500; }
  @media (hover: hover) { .more:hover > span:first-child, .who:hover b { text-decoration: underline; text-underline-offset: 3px; } }
</style>
