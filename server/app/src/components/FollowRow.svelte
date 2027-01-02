<script lang="ts">
  // The people you follow, each a tap from their page. Only them: nobody is ever suggested.
  import { app } from '../lib/store.svelte';
  import { fresh, peek } from '../lib/cache';
  import { openPerson, socialPaths, type Follows } from '../lib/social.svelte';
  import { flow, fold } from '../lib/motion';
  import { sideways } from '../lib/sideways';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let lists = $state.raw<Follows | null>(peek<Follows>(socialPaths.follows) ?? null);
  $effect(() => {
    void app.dirty;
    fresh<Follows>(socialPaths.follows).then((r) => { if (r) lists = r.data; }).catch(() => {});
  });
  const people = $derived(lists?.following ?? []);
</script>

{#if people.length}
  <nav transition:fold aria-label="People you follow">
    <div class="scroll-x row" use:sideways use:flow>
      {#each people as p (p.id)}
        <button class="one" onclick={() => openPerson(p)} title={p.name}>
          <span class="pic"><Avatar account={p} size={60} /></span><span class="name" translate="no">{p.name}</span>
        </button>
      {/each}
      <button class="one find" aria-label="Find people" onclick={() => app.navigate('/social/people')}>
        <span class="pic"><span class="plus"><Icon name="search" size={22} /></span></span><span class="name">Find</span>
      </button>
    </div>
  </nav>
{/if}

<style>
  .row { display: flex; gap: 6px; padding: 4px calc(var(--gutter) - 8px) 14px; }
  .one { flex: 0 0 84px; display: grid; justify-items: center; gap: 7px; padding: 6px 2px; border-radius: var(--radius); transition: background-color 0.2s, transform 0.15s; }
  .one:active { transform: scale(0.95); }
  .pic { display: grid; }
  .plus { display: grid; place-items: center; width: 60px; height: 60px; border-radius: 18px; border: 1px dashed color-mix(in srgb, var(--text) 30%, transparent); color: var(--dim); }
  .name { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; font-weight: 600; }
  .find .name { color: var(--dim); }
  @media (hover: hover) { .one:hover { background: rgba(var(--text-rgb), 0.07); } }
</style>
