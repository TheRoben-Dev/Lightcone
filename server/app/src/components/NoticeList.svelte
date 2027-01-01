<script lang="ts">
  // Notifications: what waits for your answer on top, then what happened. Title requests are there for admins only.
  import { untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { notices } from '../lib/notices.svelte';
  import { social } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';
  import NoticeLine from './NoticeLine.svelte';
  import Notifications from './Notifications.svelte';
  import PollCard from './PollCard.svelte';
  import RequestList from './RequestList.svelte';
  import Requests from './Requests.svelte';

  const items = $derived(notices.got?.items ?? []);
  // New ones keep their dot while this is open.
  let news = $state<string[]>([]);
  $effect(() => {
    void app.dirty;
    void notices.refresh(true);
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
  let titles = $state(0);
  const empty = $derived(!!notices.got && !items.length && !notices.polls.length && !social.info?.requests.length && !titles);
</script>

<div class="wrap">
  {#each notices.polls.filter((p) => p.open) as p (p.id)}<PollCard poll={p} />{/each}
  <Requests />
  {#if app.isAdmin}<RequestList bind:total={titles} />{/if}
  {#if items.length}
    <div transition:fold class="list" use:flow>
      {#each items.slice(0, shown) as n (n.id)}<NoticeLine {n} fresh={news.includes(n.id)} />{/each}
    </div>
    {#if items.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 25)}>Show more</button>{/if}
  {/if}
  {#each notices.polls.filter((p) => !p.open) as p (p.id)}<PollCard poll={p} />{/each}
  {#if empty}
    <div in:appear class="none dim"><Icon name="bell" size={30} /><p>Nothing yet. Likes, comments, followers and votes show up here.</p></div>
  {/if}
  {#if app.isAdmin && !tv.on && !notices.polls.some((p) => p.open)}
    <button transition:fold class="panel ask" onclick={() => { app.notices = false; notices.asking = true; }}>
      <Icon name="disk" size={22} /><span><b>Ask what to remove</b><span class="dim">Everyone votes on titles you pick, with their size and views.</span></span><Icon name="forward" size={16} />
    </button>
  {/if}
  <Notifications />
</div>

<style>
  .wrap { display: grid; gap: 12px; grid-template-columns: minmax(0, 1fr); }
  .wrap :global(.panel) { background: rgba(var(--text-rgb), 0.05); }
  .none { display: grid; justify-items: center; gap: 8px; padding: 26px 20px 18px; text-align: center; }
  .none p { margin: 0; max-width: 30ch; line-height: 1.45; }
  .ask { display: flex; align-items: center; gap: 14px; width: 100%; padding: 14px 16px; border-radius: var(--radius-lg); text-align: left; }
  .ask > span { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .ask b { font-weight: 600; font-size: 15.5px; }
  .ask .dim { font-size: 13px; line-height: 1.4; }
</style>
