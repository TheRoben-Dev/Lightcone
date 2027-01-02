<script lang="ts">
  // Watch together: who to ask, and the party starts. Also from inside a party, to ask more people.
  import { app } from '../lib/store.svelte';
  import { room, startParty } from '../lib/party.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';

  /** `more`: asks people to the party you're in. Else it starts one with app.partying. */
  let { more = false, onclose }: { more?: boolean; onclose?: () => void } = $props();
  const item = $derived(more ? room.p?.item : app.partying?.item);
  /** Everyone in a group from Messages, with one card there. */
  const group = $derived(more ? undefined : app.partying?.group);
  const open = $derived(!!item && (more || !!app.partying));
  const inside = $derived(more && room.p ? [...room.p.members.map((m) => m.who.id), ...room.p.invited.map((i) => i.id)] : []);
  let picker = $state<ReturnType<typeof PeoplePicker> | null>(null);
  let to = $state<string[]>([]);
  let busy = $state(false);
  $effect(() => { if (open && !more) to = app.partying?.to ?? []; });
  const close = () => (more ? onclose?.() : (app.partying = null));

  async function go(e: Event) {
    e.preventDefault();
    if (!item || busy || (more && !to.length)) return;
    busy = true;
    try {
      if (more) {
        await room.invite(to);
        app.notify(to.length === 1 ? `Invited ${picker?.nameOf(to[0])}` : `Invited ${to.length} people`, 'good');
      } else await startParty(item.id, to, undefined, group?.id);
      close();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet {open} onclose={close} title={more ? 'Invite people' : 'Watch together'}>
  {#if item}
    <form onsubmit={go}>
      {#if !more}
        <div class="what">
          {#if item.poster}<span class="pic"><Cover src={item.poster} /></span>{/if}
          <span class="t"><b translate="no">{item.kind === 'episode' ? item.parentTitle : item.title}</b>
            {#if item.kind === 'episode'}<span class="dim" translate="no">S{item.season ?? '?'} · E{item.index ?? '?'} · {item.title}</span>{:else if item.kind === 'show'}<span class="dim">Starts with your next episode</span>{:else if item.year}<span class="dim" translate="no">{item.year}</span>{/if}</span>
        </div>
      {/if}
      {#if group}<p class="grp">Everyone in <b translate="no">{group.name}</b> gets invited.</p>
      {:else}<PeoplePicker bind:this={picker} bind:to friends skip={inside} none={more ? 'Everyone you can invite is here already.' : 'You can invite people once you follow each other.'} />{/if}
      {#if picker && !picker.any() && !more}<button type="button" class="btn" onclick={() => { close(); app.navigate('/social/people'); }}><Icon name="search" size={18} />Find people</button>{/if}
      <button class="btn primary" disabled={busy || (more && !to.length)}><Icon name={more ? 'plane' : 'people'} size={18} />{more ? 'Invite' : to.length || group ? 'Invite and open' : 'Open without inviting'}</button>
      {#if !more}<p class="dim">Nothing plays until someone presses play. {group ? 'The group gets a card with a Join button.' : 'They get a message with a Join button.'}</p>{/if}
    </form>
  {/if}
</Sheet>

<style>
  form { display: grid; gap: 14px; }
  .what { display: flex; align-items: center; gap: 14px; }
  .pic { flex: none; width: 46px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .t { min-width: 0; display: grid; gap: 2px; font-size: 16px; }
  .t .dim { font-size: 13.5px; }
  p { margin: 0; font-size: 13.5px; line-height: 1.45; }
</style>
