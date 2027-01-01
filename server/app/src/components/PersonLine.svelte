<script lang="ts">
  // Someone in a list: picture and name open their page, what you can do stands at the end.
  import type { Snippet } from 'svelte';
  import { openPerson, type Person } from '../lib/social.svelte';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let { person, note, children }: { person: Person; note?: string; children?: Snippet } = $props();
</script>

<div class="line">
  <button class="who" onclick={() => openPerson(person)}>
    <Avatar account={person} size={42} />
    <span class="txt">
      <span class="n"><span class="nm" translate="no">{person.name}</span>{#if person.private}<Icon name="lock" size={13} />{/if}</span>
      <span class="dim s"><span translate="no">{person.username}</span>{#if note}<span>{note}</span>{:else if person.followsYou}<span>follows you</span>{/if}</span>
    </span>
  </button>
  {@render children?.()}
</div>

<style>
  .line { display: flex; align-items: center; gap: 8px; min-height: 60px; }
  .who { flex: 1; min-width: 0; display: flex; align-items: center; gap: 12px; padding: 6px 0; text-align: left; }
  .txt { min-width: 0; display: grid; gap: 1px; }
  .n { display: flex; align-items: center; gap: 6px; min-width: 0; font-weight: 650; font-size: 15.5px; }
  .n :global(svg) { flex: none; color: var(--dim); }
  .nm { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
</style>
