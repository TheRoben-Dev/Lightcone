<script lang="ts">
  // A title for a friend, with a line about why. It lands in their notifications. Only your own people
  // are here: the ones you follow and the ones who follow you.
  import { app } from '../lib/store.svelte';
  import { fresh, peek } from '../lib/cache';
  import { socialApi, socialPaths, type Follows, type Person } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  const item = $derived(app.sending);
  let lists = $state.raw<Follows | null>(peek<Follows>(socialPaths.follows) ?? null);
  let to = $state<string[]>([]);
  let note = $state('');
  let q = $state('');
  let busy = $state(false);
  $effect(() => {
    if (!item) return;
    to = [];
    note = '';
    q = '';
    fresh<Follows>(socialPaths.follows).then((r) => { if (r) lists = r.data; }).catch((e) => app.notify((e as Error).message, 'error'));
  });
  const people = $derived.by(() => {
    const all = new Map<string, Person>();
    for (const p of [...(lists?.following ?? []), ...(lists?.followers ?? [])]) all.set(p.id, p);
    return [...all.values()].sort((a, b) => a.name.localeCompare(b.name));
  });
  const shown = $derived(people.filter((p) => !q.trim() || to.includes(p.id) || `${p.name} ${p.username}`.toLowerCase().includes(q.trim().toLowerCase())));
  const toggle = (id: string) => (to = to.includes(id) ? to.filter((x) => x !== id) : to.length < 20 ? [...to, id] : to);
  const close = () => (app.sending = null);

  async function send(e: Event) {
    e.preventDefault();
    if (!item || !to.length || busy) return;
    busy = true;
    try {
      const { sent } = await socialApi.send({ to, itemId: item.id, note });
      const one = to.length === 1 ? people.find((p) => p.id === to[0])?.name : null;
      app.notify(one ? `Sent to ${one}` : `Sent to ${sent} people`, 'good');
      close();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={!!item} onclose={close} title="Send to a friend">
  {#if item}
    <form onsubmit={send}>
      <div class="what">{#if item.poster}<span class="pic"><Cover src={item.poster} /></span>{/if}<span class="t"><b translate="no">{item.title}</b>{#if item.year}<span class="dim">{item.year}</span>{/if}</span></div>
      {#if lists && !people.length}
        <p in:appear class="dim none">You can send titles to people you follow and people who follow you. Nobody yet.</p>
        <button type="button" class="btn primary" onclick={() => { close(); app.navigate('/social/people'); }}><Icon name="search" size={18} />Find people</button>
      {:else}
        {#if people.length > 8}<input transition:fold class="input" type="search" placeholder="Name or user name" aria-label="Find in your people" autocomplete="off" bind:value={q} />{/if}
        <div class="who" use:flow>
          {#each shown as p (p.id)}
            <button type="button" class="p" role="checkbox" aria-checked={to.includes(p.id)} onclick={() => toggle(p.id)}>
              <Avatar account={p} size={38} /><span class="n" translate="no">{p.name}</span>
              <span class="box" class:on={to.includes(p.id)}>{#if to.includes(p.id)}<Icon name="check" size={16} />{/if}</span>
            </button>
          {/each}
        </div>
        <textarea rows="2" maxlength="300" placeholder="Why should they watch it? Optional." aria-label="Note" bind:value={note}></textarea>
        <button class="btn primary" disabled={busy || !to.length}><Icon name="plane" size={18} />{to.length > 1 ? `Send to ${to.length} people` : 'Send'}</button>
      {/if}
    </form>
  {/if}
</Sheet>

<style>
  form { display: grid; gap: 14px; }
  .what { display: flex; align-items: center; gap: 14px; }
  .pic { flex: none; width: 46px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .t { min-width: 0; display: grid; gap: 2px; font-size: 16px; }
  .t .dim { font-size: 13.5px; }
  .who { display: grid; max-height: min(38vh, 340px); overflow-y: auto; overscroll-behavior: contain; margin: 0 -8px; }
  .p { display: flex; align-items: center; gap: 12px; min-height: 54px; padding: 0 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .p:hover { background: rgba(var(--text-rgb), 0.06); } }
  .n { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .box { flex: none; display: grid; place-items: center; width: 24px; height: 24px; border-radius: 7px; border: 2px solid var(--line); transition: background-color 0.2s, border-color 0.2s; }
  .box.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); }
  textarea { width: 100%; padding: 12px 14px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); outline: none; font-size: 16px; line-height: 1.45; resize: vertical; }
  textarea:focus { border-color: var(--accent); }
  .none { margin: 0; line-height: 1.5; }
  .input { min-height: 44px; font-size: 16px; background: var(--panel-hi); }
</style>
