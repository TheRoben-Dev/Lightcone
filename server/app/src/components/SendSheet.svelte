<script lang="ts">
  // A title for a friend, with a line about why. It lands in your messages with them. Only your own people
  // are here: the ones you follow and the ones who follow you.
  import { app } from '../lib/store.svelte';
  import { messages } from '../lib/messages.svelte';
  import { socialApi } from '../lib/social.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';

  const item = $derived(app.sending);
  let picker = $state<ReturnType<typeof PeoplePicker> | null>(null);
  let to = $state<string[]>([]);
  let note = $state('');
  let busy = $state(false);
  $effect(() => {
    if (!item) return;
    to = [];
    note = '';
  });
  const close = () => (app.sending = null);

  async function send(e: Event) {
    e.preventDefault();
    if (!item || !to.length || busy) return;
    busy = true;
    try {
      const { sent } = await socialApi.send({ to, itemId: item.id, note });
      const one = to.length === 1 ? picker?.nameOf(to[0]) : null;
      app.notify(one ? `Sent to ${one}` : to.some((x) => x.startsWith('g-')) ? `Sent to ${sent} chats` : `Sent to ${sent} people`, 'good');
      close();
      void messages.refresh();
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
      <PeoplePicker bind:this={picker} bind:to groups none="You can send titles to people you follow and people who follow you. Nobody yet." />
      {#if picker && !picker.any()}<button type="button" class="btn primary" onclick={() => { close(); app.navigate('/social/people'); }}><Icon name="search" size={18} />Find people</button>
      {:else}
        <textarea rows="2" maxlength="300" placeholder="Why should they watch it? Optional." aria-label="Note" bind:value={note}></textarea>
        <button class="btn primary" disabled={busy || !to.length}><Icon name="plane" size={18} />{to.length > 1 ? `Send to ${to.length}` : 'Send'}</button>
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
  textarea { width: 100%; padding: 12px 14px; border-radius: var(--radius); background: var(--panel-hi); border: 1px solid var(--line); outline: none; font-size: 16px; line-height: 1.45; resize: vertical; }
  textarea:focus { border-color: var(--accent); }
</style>
