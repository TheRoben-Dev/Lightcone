<script lang="ts">
  // What people say about one episode. Until you have watched it, only how much there is.
  import { app } from '../lib/store.svelte';
  import { socialApi, type EpisodeTalk } from '../lib/social.svelte';
  import { appear } from '../lib/motion';
  import ClipComments from './ClipComments.svelte';
  import Icon from './Icon.svelte';

  let { id, onchange }: { id: string; onchange?: (t: EpisodeTalk) => void } = $props();
  let talk = $state.raw<EpisodeTalk | null>(null);
  let error = $state('');
  let anyway = $state(false);
  $effect(() => {
    void app.dirty;
    const now = id, all = anyway;
    socialApi.episode(now, all).then((t) => { if (now === id && all === anyway) { talk = t; error = ''; } }).catch((e) => (error = (e as Error).message));
  });
</script>

{#if talk?.open}
  <div in:appear><ClipComments clip={talk} onchange={(t: EpisodeTalk) => { talk = t; onchange?.(t); }} /></div>
{:else if talk}
  <div in:appear class="shut">
    <span class="ring"><Icon name="eye" size={24} stroke={1.7} /></span>
    <p><b>{talk.comments === 0 ? 'Nobody has said anything yet.' : talk.comments === 1 ? '1 comment' : `${talk.comments} comments`}</b></p>
    <p class="dim">The talk opens once you’ve watched this episode.</p>
    <button class="btn" onclick={() => (anyway = true)}>Show it anyway</button>
  </div>
{:else if error}<p in:appear class="dim">{error}</p>{/if}

<style>
  .shut { display: grid; justify-items: center; gap: 8px; padding: 22px 16px; text-align: center; }
  .shut p { margin: 0; }
  .shut .btn { margin-top: 8px; }
  .ring { display: grid; place-items: center; width: 56px; height: 56px; border-radius: 50%; background: var(--panel-hi); }
</style>
