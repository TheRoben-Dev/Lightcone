<script lang="ts">
  // Your chats, the latest first, and below them your own people you haven't written with yet: only the ones
  // you follow who follow you back. Nobody else is ever listed.
  import { app } from '../lib/store.svelte';
  import { fresh, peek } from '../lib/cache';
  import { ago } from '../lib/clips.svelte';
  import { live } from '../lib/live';
  import { messages, told } from '../lib/messages.svelte';
  import { socialPaths, type By, type Follows } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { online } from '../lib/online.svelte';
  import Avatar from './Avatar.svelte';
  import OnlineDot from './OnlineDot.svelte';
  import ChatFace from './ChatFace.svelte';
  import GroupSheet from './GroupSheet.svelte';
  import Icon from './Icon.svelte';

  let lists = $state.raw<Follows | null>(peek<Follows>(socialPaths.follows) ?? null);
  let q = $state('');
  $effect(() => {
    void app.dirty;
    fresh<Follows>(socialPaths.follows).then((r) => { if (r) lists = r.data; }).catch(() => {});
  });
  $effect(() => live.keepLooking(() => void messages.refresh(), 5000));
  const chats = $derived(messages.got?.chats ?? []);
  const others = $derived((lists?.following ?? []).filter((p) => p.followsYou && !chats.some((c) => c.with.id === p.id)).sort((a, b) => a.name.localeCompare(b.name)));
  let making = $state(false);
  const mutual = $derived((lists?.following ?? []).filter((p) => p.followsYou).length);
  const fits = (p: By) => !q.trim() || `${p.name} ${p.username ?? ''}`.toLowerCase().includes(q.trim().toLowerCase());
  const shownChats = $derived(chats.filter((c) => fits(c.with)));
  const shownOthers = $derived(others.filter(fits));
</script>

<div class="wrap">
  {#if mutual > 1}<button transition:fold class="line new-group" onclick={() => (making = true)}><span class="plus"><Icon name="people" size={20} /></span><b>New group</b></button>{/if}
  {#if chats.length + others.length > 8}<input transition:fold class="input" type="search" placeholder="Name or user name" aria-label="Find in your people" autocomplete="off" bind:value={q} />{/if}
  {#if shownChats.length}
    <div use:flow>
      {#each shownChats as c (c.with.id)}
        <button class="line" class:new={c.unread} onclick={() => messages.open(c.with.id)}>
          <ChatFace chat={c.with} status />
          <span class="txt">
            <span class="top"><b translate="no">{c.with.name}</b><span class="dim at">{ago(c.at)}</span></span>
            <span class="last">{#if c.event}<span translate="no">{told(c.event, app.account?.id)}</span>{:else}{#if c.mine}<span>You:</span>{' '}{:else if c.from}<span translate="no">{c.from}:</span>{' '}{/if}{#if c.title && !c.text}<Icon name="film" size={14} />{/if}<span translate="no">{c.text ?? c.title ?? (c.gif ? 'GIF' : c.swipe ? 'Swipe to match' : '')}</span>{/if}</span>
          </span>
          {#if c.unread}<span in:appear class="count" aria-label="{c.unread} unread">{c.unread > 99 ? '99+' : c.unread}</span>{/if}
        </button>
      {/each}
    </div>
  {/if}
  {#if shownOthers.length}
    <section transition:fold>
      <h4 class="dim">{chats.length ? 'Write to someone else' : 'Write to someone'}</h4>
      <div use:flow>{#each shownOthers as p (p.id)}<button class="line one" onclick={() => messages.open(p.id)}><OnlineDot on={online.of(p.id)} size={38}><Avatar account={p} size={38} /></OnlineDot><b translate="no">{p.name}</b></button>{/each}</div>
    </section>
  {/if}
  {#if messages.got && lists && !chats.length && !others.length}
    <div in:appear class="none dim"><Icon name="mail" size={30} /><p>You can write to people once you follow each other.</p><button class="btn" onclick={() => { messages.close(); app.navigate('/social/people'); }}><Icon name="search" size={18} />Find people</button></div>
  {/if}
</div>

<GroupSheet open={making} onclose={() => (making = false)} />

<style>
  .new-group { min-height: 54px; }
  .plus { flex: none; display: grid; place-items: center; width: 46px; height: 38px; color: var(--accent-text); }
  .wrap { display: grid; gap: 10px; grid-template-columns: minmax(0, 1fr); }
  .input { min-height: 44px; font-size: 16px; background: var(--panel-hi); }
  .line { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 64px; padding: 8px; border-radius: var(--radius); text-align: left; }
  .one { min-height: 52px; padding: 6px 8px 6px 12px; }
  @media (hover: hover) { .line:hover { background: rgba(var(--text-rgb), 0.06); } }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .top { display: flex; align-items: baseline; justify-content: space-between; gap: 10px; }
  b { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 650; font-size: 15.5px; }
  .at { flex: none; font-size: 12.5px; }
  .last { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 14px; color: var(--dim); }
  .last :global(svg) { margin-right: 5px; vertical-align: -2px; }
  .new .last { color: var(--text); font-weight: 600; }
  .count { flex: none; min-width: 20px; padding: 0 6px; border-radius: 10px; background: var(--accent); color: var(--on-accent); font-size: 12px; font-weight: 700; line-height: 20px; text-align: center; }
  h4 { margin: 6px 8px 4px; font-size: 13px; font-weight: 600; }
  .none { display: grid; justify-items: center; gap: 10px; padding: 26px 20px 18px; text-align: center; }
  .none p { margin: 0; max-width: 30ch; line-height: 1.45; }
</style>
