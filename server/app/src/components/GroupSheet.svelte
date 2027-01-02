<script lang="ts">
  // A group: making one, or who is in it, what it's called, and the way out.
  import { untrack } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { groupsApi, messages, MOST, type With } from '../lib/messages.svelte';
  import { openPerson } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { online } from '../lib/online.svelte';
  import Avatar from './Avatar.svelte';
  import OnlineDot from './OnlineDot.svelte';
  import Icon from './Icon.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';
  import Toggle from './Toggle.svelte';

  let { open, group, onclose, onchange }: { open: boolean; /** Without one it makes a new one. */ group?: With | null; onclose: () => void; onchange?: (g: With) => void } = $props();
  const g = $derived(group?.group);
  const me = $derived(app.account?.id);
  let name = $state('');
  let to = $state<string[]>([]);
  let adding = $state(false);
  let busy = $state(false);
  $effect(() => {
    if (!open) return;
    untrack(() => { name = g?.named ? group!.name : ''; to = []; adding = false; });
  });
  const renamed = $derived(!!g && name.trim() !== (g.named ? group!.name : ''));

  async function doing(f: () => Promise<With | void>) {
    if (busy) return;
    busy = true;
    try {
      const now = await f();
      if (now) onchange?.(now);
      void messages.refresh();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  const make = () => doing(async () => {
    const made = await groupsApi.make(to, name.trim());
    onclose();
    messages.open(made.id);
  });
  const rename = (e: Event) => { e.preventDefault(); if (renamed) void doing(() => groupsApi.rename(group!.id, name.trim())); };
  const add = () => doing(async () => {
    const now = await groupsApi.add(group!.id, to);
    to = [];
    adding = false;
    return now;
  });
  function out(id: string, who: string) {
    const mine = id === me;
    if (!confirm(mine ? 'Leave this group? You won’t see its messages any more.' : `Remove ${who} from the group?`)) return;
    void doing(async () => {
      const now = await groupsApi.out(group!.id, id);
      if (!mine) return now;
      onclose();
      messages.open();
    });
  }
</script>

<Sheet {open} {onclose} title={g ? 'Group' : 'New group'}>
  <div class="all">
    <form onsubmit={(e) => (g ? rename(e) : e.preventDefault())}>
      <input class="input" bind:value={name} maxlength="40" placeholder={g && !g.named ? group?.name : 'Name (optional)'} aria-label="Name of the group" autocomplete="off" />
      {#if renamed}<button transition:fold class="btn primary" disabled={busy}>Save</button>{/if}
    </form>
    {#if g}
      <div class="who" use:flow>
        {#each g.people as p (p.id)}
          <div class="p">
            <button class="face" onclick={() => { onclose(); messages.close(); openPerson(p); }}><OnlineDot on={online.of(p.id)} size={38}><Avatar account={p} size={38} /></OnlineDot><span class="n"><b translate="no">{p.name}</b>{#if p.id === me}<span class="dim">You</span>{:else if p.id === g.owner}<span in:appear class="dim">Runs the group</span>{/if}</span></button>
            {#if g.owner === me && p.id !== me}<button class="btn round ghost" disabled={busy} onclick={() => out(p.id, p.name)} aria-label="Remove {p.name}" title="Remove from the group"><Icon name="x" size={17} /></button>{/if}
          </div>
        {/each}
      </div>
      {#if adding}
        <div transition:fold class="adding">
          <PeoplePicker bind:to friends most={MOST - g.people.length} skip={g.people.map((p) => p.id)} none="Everyone you can add is here already." />
          <p class="dim">They see what’s written from now on, not what came before.</p>
          <div class="do"><button class="btn" onclick={() => { adding = false; to = []; }}>Cancel</button><button class="btn primary" disabled={busy || !to.length} onclick={add}>Add</button></div>
        </div>
      {:else if g.people.length < MOST}<button transition:fold class="btn" onclick={() => (adding = true)}><Icon name="plus" size={18} />Add people</button>{/if}
      <div class="group panel"><Toggle label="Mute" hint="No notifications from this group. The number in the menu still counts." checked={g.muted} onchange={(muted) => doing(() => groupsApi.mute(group!.id, muted))} /></div>
      <button class="btn" disabled={busy} onclick={() => out(me!, '')}><Icon name="signout" size={18} />Leave the group</button>
    {:else}
      <PeoplePicker bind:to friends most={MOST - 1} none="You can add people once you follow each other." />
      <button class="btn primary" disabled={busy || to.length < 2} onclick={make}>{to.length < 2 ? 'Pick at least two people' : 'Make the group'}</button>
    {/if}
  </div>
</Sheet>

<style>
  .all { display: grid; gap: 14px; grid-template-columns: minmax(0, 1fr); }
  form { display: flex; gap: 8px; }
  .input { flex: 1; min-width: 0; min-height: 46px; font-size: 16px; }
  .who { display: grid; margin: 0 -8px; }
  .p { display: flex; align-items: center; }
  .face { flex: 1; min-width: 0; display: flex; align-items: center; gap: 12px; min-height: 54px; padding: 0 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .face:hover { background: rgba(var(--text-rgb), 0.06); } }
  .n { min-width: 0; display: grid; }
  .n b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .n .dim { font-size: 13px; }
  .adding { display: grid; gap: 12px; }
  p { margin: 0; font-size: 13.5px; line-height: 1.45; }
  .do { display: flex; gap: 8px; }
  .do .btn { flex: 1; }
</style>
