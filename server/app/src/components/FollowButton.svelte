<script lang="ts">
  // Follow, ask to follow, or stop. It says what it will do, or how things stand.
  import { social, type Person } from '../lib/social.svelte';

  let { person, big = false, onchange }: { person: Person; big?: boolean; onchange: (p: Person) => void } = $props();
  let busy = $state(false);
  async function flip() {
    if (person.follows === 'yes' && person.private && !confirm(`Stop following ${person.name}? Their page is private, so you’d have to ask again.`)) return;
    busy = true;
    const now = await social.follow(person, person.follows === 'no');
    busy = false;
    if (now) onchange(now);
  }
</script>

<button class="btn" class:primary={person.follows === 'no'} class:small={!big} disabled={busy} onclick={flip} title={person.follows === 'yes' ? 'Stop following' : person.follows === 'asked' ? 'Take the request back' : undefined}>
  {person.follows === 'yes' ? 'Following' : person.follows === 'asked' ? 'Requested' : person.private ? 'Ask to follow' : person.followsYou ? 'Follow back' : 'Follow'}
</button>

<style>
  .small { min-height: 40px; padding: 0 14px; font-size: 14px; }
</style>
