<script lang="ts">
  // Notifications: who waits for your answer on top, then what happened. Title requests and polls themselves are in the Ballot Box.
  import { untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { social } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import Icon from './Icon.svelte';
  import NoticeLine from './NoticeLine.svelte';
  import Notifications from './Notifications.svelte';
  import Requests from './Requests.svelte';

  // What admins have to fix stays on top until it is done.
  const items = $derived([...(notices.got?.items ?? [])].sort((a, b) => Number(!!b.report) - Number(!!a.report)));
  // New ones keep their dot while this is open.
  let news = $state<string[]>([]);
  $effect(() => {
    void app.dirty;
    void notices.refresh();
    void social.refresh();
  });
  $effect(() => {
    const unseen = items.filter((n) => !n.seen).map((n) => n.id);
    untrack(() => {
      const more = unseen.filter((id) => !news.includes(id));
      if (!more.length) return;
      news = [...news, ...more];
      void notices.see();
    });
  });
  let shown = $state(25);
  const empty = $derived(!!notices.got && !items.length && !social.info?.requests.length);
</script>

<div class="wrap">
  <Requests />
  {#if items.length}
    <div transition:fold class="list" use:flow>
      {#each items.slice(0, shown) as n (n.id)}<NoticeLine {n} fresh={news.includes(n.id)} />{/each}
    </div>
    {#if items.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 25)}>Show more</button>{/if}
  {/if}
  {#if empty}
    <div in:appear class="none dim"><Icon name="bell" size={30} /><p>Nothing yet. Likes, comments, followers and votes show up here.</p></div>
  {/if}
  <Notifications />
</div>

<style>
  .wrap { display: grid; gap: 12px; grid-template-columns: minmax(0, 1fr); }
  .wrap :global(.panel) { background: rgba(var(--text-rgb), 0.05); }
  .none { display: grid; justify-items: center; gap: 8px; padding: 26px 20px 18px; text-align: center; }
  .none p { margin: 0; max-width: 30ch; line-height: 1.45; }
</style>
