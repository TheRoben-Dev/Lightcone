<script lang="ts">
  // Messages, next to Notifications: the list, or what you and one person wrote.
  import { app } from '../lib/store.svelte';
  import { messages } from '../lib/messages.svelte';
  import { openPerson, type By } from '../lib/social.svelte';
  import { appear } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Chat from './Chat.svelte';
  import ChatList from './ChatList.svelte';
  import Icon from './Icon.svelte';
  import SidePop from './SidePop.svelte';

  let chat = $state<ReturnType<typeof Chat> | null>(null);
  let met = $state.raw<By | null>(null);
  const who = $derived(met?.id === app.chat ? met : messages.got?.chats.find((c) => c.with.id === app.chat)?.with);
</script>

{#snippet person()}
  <div class="head">
    <button class="btn round ghost" onclick={() => messages.open()} aria-label="All messages" title="All messages"><Icon name="back" /></button>
    {#if who}<button in:appear class="who" onclick={() => { messages.close(); openPerson(who!); }}><Avatar account={who} size={34} /><b translate="no">{who.name}</b></button>{/if}
  </div>
{/snippet}

<SidePop open={app.chat !== null} onclose={() => messages.close()} title="Messages" pop="messages" head={app.chat ? person : undefined} scroller={() => chat?.log()}>
  {#key app.chat}<div in:appear>{#if app.chat}<Chat bind:this={chat} id={app.chat} onmet={(p) => (met = p)} />{:else}<ChatList />{/if}</div>{/key}
</SidePop>

<style>
  .head { flex: 1; min-width: 0; display: flex; align-items: center; gap: 4px; margin-left: -10px; padding-bottom: 4px; }
  .who { min-width: 0; display: flex; align-items: center; gap: 10px; min-height: 44px; padding-right: 12px; font-size: 16.5px; }
  .who b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 650; }
</style>
