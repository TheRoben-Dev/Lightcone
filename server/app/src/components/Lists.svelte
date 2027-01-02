<script lang="ts">
  // Shared lists: yours and the ones you add to, the ones you follow, and new ones from people you follow.
  import { fresh, peek } from '../lib/cache';
  import { app } from '../lib/store.svelte';
  import { listPath, socialPaths, type SharedList } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';
  import ListSheet from './ListSheet.svelte';
  import ListTile from './ListTile.svelte';

  const path = socialPaths.lists();
  let all = $state.raw<SharedList[] | null>(peek<SharedList[]>(path) ?? null);
  let making = $state(false);
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<SharedList[]>(path).then((r) => { if (r) { all = r.data; error = ''; } }).catch((e) => (error = (e as Error).message));
  });
  const groups = $derived([
    { title: 'Yours and the ones you add to', of: (all ?? []).filter((l) => l.mayAdd) },
    { title: 'You follow', of: (all ?? []).filter((l) => !l.mayAdd && l.follows) },
    { title: 'From people you follow', of: (all ?? []).filter((l) => !l.mayAdd && !l.follows) },
  ].filter((g) => g.of.length));
</script>

<div class="page">
  {#if !tv.on}<button class="btn" onclick={() => (making = true)}><Icon name="plus" size={18} />New shared list</button>{/if}
  {#each groups as g (g.title)}
    <section transition:fold><h2 class="label">{g.title}</h2><div class="grid" use:flow>{#each g.of as l (l.id)}<ListTile list={l} />{/each}</div></section>
  {/each}
  {#if error && !all}<p in:appear class="dim none">{error}</p>
  {:else if all && !all.length}
    <div in:appear class="panel none"><Icon name="collection" size={42} stroke={1.4} /><p><b>No shared lists yet.</b></p><p class="dim">Make one and let friends follow it or add to it. A collection of yours can become one too: open it and choose Share with friends.</p></div>
  {/if}
</div>
<ListSheet open={making} onclose={() => (making = false)} ondone={(l) => { making = false; app.navigate(listPath(l.id)); }} />

<style>
  .page { padding: 4px var(--gutter) 30px; max-width: 1760px; }
  section { margin-top: 22px; }
  h2 { margin: 0 0 12px; font-size: 19px; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 270px), 1fr)); gap: 16px; }
  .none { display: grid; justify-items: center; gap: 8px; margin-top: 18px; padding: 44px 24px; border-radius: var(--radius-lg); text-align: center; }
  .none p { margin: 0; max-width: 46ch; line-height: 1.5; }
</style>
