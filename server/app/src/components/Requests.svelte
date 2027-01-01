<script lang="ts">
  // People who asked to follow you. Once let in, the line stays to offer following them back.
  import { app } from '../lib/store.svelte';
  import { social, socialApi, type Person } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import FollowButton from './FollowButton.svelte';
  import Icon from './Icon.svelte';
  import PersonLine from './PersonLine.svelte';

  let { title = true }: { title?: boolean } = $props();
  let done = $state<Person[]>([]);
  let busy = $state('');
  const asking = $derived((social.info?.requests ?? []).filter((p) => !done.some((d) => d.id === p.id)));

  async function answer(p: Person, yes: boolean) {
    busy = p.id;
    try {
      const now = await socialApi.answer(p.id, yes);
      if (yes) done = [...done, now];
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = '';
      social.changed();
    }
  }
</script>

{#if asking.length || done.length}
  <section transition:fold class="panel req">
    {#if title}<h2 class="label">Follow requests</h2>{/if}
    <div use:flow>
      {#each [...asking, ...done] as p (p.id)}
        <div>
          {#if done.includes(p)}
            <PersonLine person={p} note="follows you now">{#if p.follows === 'no'}<FollowButton person={p} onchange={(n) => (done = done.map((d) => (d.id === n.id ? n : d)))} />{:else}<span in:appear class="dim ok"><Icon name="check" size={18} /></span>{/if}</PersonLine>
          {:else}
            <PersonLine person={p} note="wants to follow you" />
            <div class="two"><button class="btn primary" disabled={busy === p.id} onclick={() => answer(p, true)}>Accept</button><button class="btn" disabled={busy === p.id} onclick={() => answer(p, false)}>Decline</button></div>
          {/if}
        </div>
      {/each}
    </div>
  </section>
{/if}

<style>
  .req { padding: 14px 14px 8px; border-radius: var(--radius-lg); }
  h2 { margin: 0 2px 4px; font-size: 15.5px; font-weight: 700; }
  .two { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; max-width: 320px; margin-bottom: 8px; }
  .two .btn { min-height: 40px; font-size: 14px; }
  .ok { padding: 0 10px; }
</style>
