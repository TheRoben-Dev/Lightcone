<script lang="ts">
  // Ticking some of your own people: the ones you follow and the ones who follow you. Nobody else is ever listed.
  import { app } from '../lib/store.svelte';
  import { fresh, peek } from '../lib/cache';
  import { messages } from '../lib/messages.svelte';
  import { socialPaths, type By, type Follows, type Person } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import ChatFace from './ChatFace.svelte';
  import Icon from './Icon.svelte';

  let { to = $bindable(), had = [], most = 20, seers = false, friends = false, skip = [], groups = false, none }: { to: string[]; /** Picked before, listed also when you lost touch. */ had?: By[]; most?: number; /** Only those who can see your page. */ seers?: boolean; /** Only those who follow each other. */ friends?: boolean; /** Left out. */ skip?: string[]; /** Your groups in Messages too, on top. */ groups?: boolean; none: string } = $props();
  let lists = $state.raw<Follows | null>(peek<Follows>(socialPaths.follows) ?? null);
  let q = $state('');
  fresh<Follows>(socialPaths.follows).then((r) => { if (r) lists = r.data; }).catch((e) => app.notify((e as Error).message, 'error'));
  const people = $derived.by(() => {
    const all = new Map<string, By | Person>();
    for (const p of [...had, ...(lists?.following ?? []), ...(lists?.followers ?? [])]) all.set(p.id, p);
    if (seers) for (const id of lists?.outside ?? []) if (!had.some((h) => h.id === id)) all.delete(id);
    if (friends) {
      const back = new Set(lists?.followers.map((p) => p.id));
      const mine = new Set(lists?.following.map((p) => p.id));
      for (const id of all.keys()) if (!back.has(id) || !mine.has(id)) all.delete(id);
    }
    for (const id of skip) all.delete(id);
    const yours = groups ? (messages.got?.chats ?? []).map((c) => c.with).filter((c) => c.group) : [];
    return [...yours, ...[...all.values()].sort((a, b) => a.name.localeCompare(b.name))];
  });
  const shown = $derived(people.filter((p) => !q.trim() || to.includes(p.id) || `${p.name} ${p.username ?? ''}`.toLowerCase().includes(q.trim().toLowerCase())));
  const toggle = (id: string) => (to = to.includes(id) ? to.filter((x) => x !== id) : to.length < most ? [...to, id] : to);
  export const nameOf = (id: string) => people.find((p) => p.id === id)?.name ?? '';
  export const any = () => !lists || !!people.length;
</script>

{#if lists && !people.length}<p in:appear class="dim none">{none}</p>
{:else}
  {#if people.length > 8}<input transition:fold class="input" type="search" placeholder="Name or user name" aria-label="Find in your people" autocomplete="off" bind:value={q} />{/if}
  <div class="who" use:flow>
    {#each shown as p (p.id)}
      <button type="button" class="p" role="checkbox" aria-checked={to.includes(p.id)} onclick={() => toggle(p.id)}>
        <ChatFace chat={p} size={38} /><span class="n" translate="no">{p.name}</span>
        <span class="box" class:on={to.includes(p.id)}>{#if to.includes(p.id)}<Icon name="check" size={16} />{/if}</span>
      </button>
    {/each}
  </div>
{/if}
{#if seers && lists?.outside.length}<p transition:fold class="dim out">Your page is private, so only people who follow you can be picked.</p>{/if}

<style>
  .who { display: grid; max-height: min(38vh, 340px); overflow-y: auto; overscroll-behavior: contain; margin: 0 -8px; }
  .p { display: flex; align-items: center; gap: 12px; min-height: 54px; padding: 0 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .p:hover { background: rgba(var(--text-rgb), 0.06); } }
  .n { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .box { flex: none; display: grid; place-items: center; width: 24px; height: 24px; border-radius: 7px; border: 2px solid var(--line); transition: background-color 0.2s, border-color 0.2s; }
  .box.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); }
  .out { margin: 6px 0 0; font-size: 13.5px; line-height: 1.45; }
  .none { margin: 0; line-height: 1.5; }
  .input { min-height: 44px; font-size: 16px; background: var(--panel-hi); }
</style>
