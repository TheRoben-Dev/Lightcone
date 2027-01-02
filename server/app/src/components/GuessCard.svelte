<script lang="ts">
  // Under a title in the chat: the guess that came with it, and how close it was.
  import { writeReview } from '../lib/actions';
  import { guessApi, verdict, type Guessed } from '../lib/guesses';
  import { messages, type ChatTitle } from '../lib/messages.svelte';
  import { appear } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import Icon from './Icon.svelte';
  import Stars from './Stars.svelte';

  let { guess: g, mine, name, title }: { guess: Guessed; mine: boolean; name: string; title: ChatTitle } = $props();
  const said = $derived(verdict(g.points, g.rating));
  let busy = $state(false);
  async function run(f: () => Promise<unknown>) {
    busy = true;
    try {
      // The chat hears about it and draws it anew.
      await f();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  function rate() {
    messages.close();
    writeReview(g.rate!);
  }
</script>

{#key g.state}
  <div in:appear class="guess">
    {#if g.state === 'done'}
      <div class="two">
        <span class="dim">{#if mine}You guessed{:else}<span translate="no">{name}</span> guessed{/if}</span><Stars value={g.points} size={15} />
        <span class="dim">{#if mine}<span translate="no">{name}</span> gave it{:else}You gave it{/if}</span><Stars value={g.rating} size={15} />
      </div>
      <b class="v" class:hit={Math.abs(g.points - g.rating) <= 1}>{#if g.points === g.rating}<Icon name="check" size={15} />{/if}{said[0].toUpperCase() + said.slice(1)}</b>
    {:else if g.state === 'passed'}
      <span class="dim">{#if mine}<span translate="no">{name}</span> keeps their rating to themselves{:else}You keep your rating to yourself{/if}</span>
    {:else if mine}
      <div class="two"><span class="dim">You guessed</span><Stars value={g.points} size={15} /></div>
      <span class="dim">You’ll both see how close it was once <span translate="no">{name}</span> has rated it.</span>
    {:else}
      <span><span translate="no">{name}</span> guessed what you’ll give it.</span>
      <span class="dim">{g.had ? 'You’ve rated it already. Show each other?' : 'You’ll both see the guess and your rating once you’ve rated it.'}</span>
      <div class="do">
        {#if g.had}<button class="btn primary" disabled={busy} onclick={() => run(() => guessApi.show(g.id))}>Show both</button>
        {:else if g.rate}<button class="btn primary" disabled={busy} onclick={rate} aria-label="Rate {title.name}"><Icon name="star" size={15} />Rate it</button>{/if}
        <button class="btn ghost" disabled={busy} onclick={() => run(() => guessApi.pass(g.id))}>Keep mine to myself</button>
      </div>
    {/if}
  </div>
{/key}

<style>
  .guess { width: 270px; max-width: 100%; display: grid; gap: 4px; padding: 9px 12px; border-radius: min(18px, calc(var(--radius) * 1.4)); border: 1px solid var(--line); font-size: 13.5px; line-height: 1.4; text-align: left; overflow-wrap: anywhere; }
  .two { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center; gap: 3px 10px; }
  .v { display: flex; align-items: center; gap: 5px; font-size: 14px; }
  .hit { color: var(--accent-text); }
  .do { display: flex; flex-wrap: wrap; gap: 4px; padding-top: 4px; }
  .do .btn { min-height: 38px; padding: 0 12px; font-size: 13.5px; }
</style>
