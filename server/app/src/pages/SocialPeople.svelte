<script lang="ts">
  // Finding people, answering who asked to follow you, and your own two lists.
  import { app } from '../lib/store.svelte';
  import { fresh, peek } from '../lib/cache';
  import { social, socialApi, socialPaths, type Follows, type Person } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import FindPeople from '../components/FindPeople.svelte';
  import FollowButton from '../components/FollowButton.svelte';
  import Icon from '../components/Icon.svelte';
  import PersonLine from '../components/PersonLine.svelte';
  import Requests from '../components/Requests.svelte';

  let lists = $state.raw<Follows | null>(peek<Follows>(socialPaths.follows) ?? null);
  let tab = $state<'following' | 'followers'>(app.route.query.get('show') === 'followers' ? 'followers' : 'following');
  $effect(() => {
    void app.dirty;
    fresh<Follows>(socialPaths.follows).then((r) => { if (r) lists = r.data; }).catch(() => {});
  });
  void social.refresh();
  const rows = $derived(tab === 'followers' ? lists?.followers ?? [] : [...(lists?.asked ?? []), ...(lists?.following ?? [])]);

  async function drop(p: Person) {
    if (!confirm(`Remove ${p.name} as a follower? They aren’t told.`)) return;
    try {
      await socialApi.unfollower(p.id);
      social.changed();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<div class="top"><button class="btn ghost" onclick={() => app.back('/social')}><Icon name="back" />Back</button></div>
<div class="page">
  <h1 class="label">People</h1>
  <div class="cols">
    <div class="col">
      <section class="panel box"><h2 class="label">Find people</h2><FindPeople /></section>
      <Requests />
    </div>
    <section class="panel box">
      <div class="seg" role="radiogroup" aria-label="People">
        <button role="radio" aria-checked={tab === 'following'} class:on={tab === 'following'} onclick={() => (tab = 'following')}>Following{#if lists} <span class="n">{lists.following.length}</span>{/if}</button>
        <button role="radio" aria-checked={tab === 'followers'} class:on={tab === 'followers'} onclick={() => (tab = 'followers')}>Followers{#if lists} <span class="n">{lists.followers.length}</span>{/if}</button>
      </div>
      <div use:flow>
        {#each rows as p (p.id)}
          <PersonLine person={p}>
            {#if tab === 'followers'}
              {#if p.follows !== 'yes'}<FollowButton person={p} onchange={() => {}} />{/if}
              <button class="btn ghost round" onclick={() => drop(p)} aria-label="Remove {p.name}" title="Remove as a follower"><Icon name="x" size={18} /></button>
            {:else}<FollowButton person={p} onchange={() => {}} />{/if}
          </PersonLine>
        {/each}
      </div>
      {#if lists && !rows.length}{#key tab}<p in:appear class="dim none">{tab === 'followers' ? 'Nobody follows you yet.' : 'You don’t follow anyone yet. Find them by name.'}</p>{/key}{/if}
    </section>
  </div>
</div>

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 0; }
  .top .btn { margin-left: -12px; padding: 0 12px; }
  .page { max-width: 1500px; padding: 0 var(--gutter) 30px; }
  h1 { margin: 6px 0 16px; font-size: 30px; font-weight: 800; letter-spacing: -0.02em; }
  .cols { display: grid; grid-template-columns: minmax(0, 1fr); gap: 16px; align-items: start; }
  .col { display: grid; gap: 16px; }
  @media (min-width: 1000px) { .cols { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  .box { padding: 16px; border-radius: var(--radius-lg); }
  h2 { margin: 0 2px 10px; font-size: 16px; font-weight: 700; }
  .seg { display: grid; grid-template-columns: 1fr 1fr; gap: 3px; padding: 3px; margin-bottom: 8px; border-radius: var(--radius); background: var(--panel-hi); }
  .seg button { min-height: 40px; border-radius: calc(var(--radius) - 2px); font-size: 14.5px; font-weight: 600; color: var(--dim); transition: background-color 0.25s, color 0.25s; }
  .seg button.on { background: var(--text); color: var(--bg); }
  .n { margin-left: 3px; opacity: 0.6; font-variant-numeric: tabular-nums; }
  .none { margin: 20px 4px; text-align: center; }
</style>
