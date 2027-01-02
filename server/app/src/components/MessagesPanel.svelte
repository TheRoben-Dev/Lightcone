<script lang="ts">
  // Messages, next to Notifications: the list, or what you and one person wrote.
  import { app } from '../lib/store.svelte';
  import { messages, type With } from '../lib/messages.svelte';
  import { online } from '../lib/online.svelte';
  import { openPerson } from '../lib/social.svelte';
  import { appear } from '../lib/motion';
  import Chat from './Chat.svelte';
  import ChatFace from './ChatFace.svelte';
  import ChatList from './ChatList.svelte';
  import GroupSheet from './GroupSheet.svelte';
  import Icon from './Icon.svelte';
  import SidePop from './SidePop.svelte';

  let chat = $state<ReturnType<typeof Chat> | null>(null);
  let met = $state.raw<With | null>(null);
  let about = $state(false);
  $effect(() => { void app.chat; about = false; });
  $effect(() => { if (app.chat !== null) return online.watch(); });
  const who = $derived(met?.id === app.chat ? met : messages.got?.chats.find((c) => c.with.id === app.chat)?.with);
</script>

{#snippet person()}
  <div class="head">
    <button class="btn round ghost" onclick={() => messages.open()} aria-label="All messages" title="All messages"><Icon name="back" /></button>
    {#if who}<button in:appear class="who" onclick={() => { if (who!.group) return void (about = true); messages.close(); openPerson(who!); }}><ChatFace chat={who} size={34} status /><span class="t"><b translate="no">{who.name}</b>{#if who.group}<span class="dim">{who.group.people.length === 1 ? '1 person' : `${who.group.people.length} people`}{#if online.count(who)}, {online.count(who)} online{/if}</span>{:else if online.of(who.id) !== undefined}<span class="dim">{online.of(who.id) ? 'Online' : 'Offline'}</span>{/if}</span></button>{/if}
  </div>
{/snippet}

<SidePop open={app.chat !== null} onclose={() => messages.close()} title="Messages" pop="messages" head={app.chat ? person : undefined} scroller={() => chat?.log()}>
  {#key app.chat}<div in:appear>{#if app.chat}<Chat bind:this={chat} id={app.chat} onmet={(p) => (met = p)} />{:else}<ChatList />{/if}</div>{/key}
</SidePop>
<GroupSheet open={about && !!who?.group} group={who} onclose={() => (about = false)} onchange={(g) => (met = g)} />

<style>
  .head { flex: 1; min-width: 0; display: flex; align-items: center; gap: 4px; margin-left: -10px; padding-bottom: 4px; }
  .who { min-width: 0; display: flex; align-items: center; gap: 10px; min-height: 44px; padding-right: 12px; font-size: 16.5px; }
  .t { min-width: 0; display: grid; text-align: left; line-height: 1.25; }
  .t .dim { font-size: 12.5px; }
  .who b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 650; }
</style>
