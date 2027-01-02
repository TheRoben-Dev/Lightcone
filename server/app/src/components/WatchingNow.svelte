<script lang="ts">
  // What friends are watching right now, with a button to ask to join. Nothing at all when nobody is.
  import { app, itemPath } from '../lib/store.svelte';
  import { live } from '../lib/live';
  import { fold, flow } from '../lib/motion';
  import { sideways } from '../lib/sideways';
  import { openPerson, social } from '../lib/social.svelte';
  import { watching, type Watcher } from '../lib/watching.svelte';
  import { fmtLeft } from '../lib/watchtime';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';

  /** `offer`: says that it can be turned on, for someone who shares nothing yet. */
  let { offer = false }: { offer?: boolean } = $props();
  const NO = 'watching-no';
  let no = $state(localStorage.getItem(NO) === app.account?.id);
  $effect(() => {
    if (!watching.mine) void watching.load();
    const look = () => void watching.refresh();
    let soon = 0;
    // The next episode is a stop and a start: looked at once.
    const off = live.on('watching', () => { clearTimeout(soon); soon = window.setTimeout(look, 400); });
    const stop = live.keepLooking(look, 20000);
    return () => { clearTimeout(soon); off(); stop(); };
  });
  const names = (w: Watcher) => (w.who.length < 3 ? w.who.map((x) => x.name).join(' and ') : `${w.who[0].name} and ${w.who.length - 1} others`);
  const offering = $derived(offer && !no && watching.mine?.on === false && !!social.info?.following);
  function never() {
    no = true;
    if (app.account) localStorage.setItem(NO, app.account.id);
  }
</script>

{#if watching.now.length}
  <section transition:fold class="now" aria-label="Watching now">
    <h2 class="label">Watching now</h2>
    <div class="scroll-x track" use:sideways use:flow>
      {#each watching.now as w (w.who[0].id)}
        {@const i = w.item}
        <div class="one panel">
          <button class="pic" onclick={() => app.navigate(itemPath(i.kind === 'episode' && i.parentId ? i.parentId : i.id))} aria-label={i.kind === 'episode' ? i.parentTitle : i.title} data-raw>{#if i.poster}<Cover src={i.poster} />{/if}</button>
          <div class="t">
            <button class="who" onclick={() => openPerson(w.who[0])} data-raw>{#each w.who.slice(0, 3) as p (p.id)}<Avatar account={p} size={24} />{/each}<span translate="no">{names(w)}</span></button>
            <b translate="no">{i.kind === 'episode' ? i.parentTitle : i.title}</b>
            <span class="dim sub">{#if i.kind === 'episode'}<span translate="no">S{i.season ?? '?'} E{i.index ?? '?'}</span>{/if}<span>{w.paused ? 'Paused' : fmtLeft(w.duration - w.position)}</span>{#if w.cast}<span>On a TV</span>{:else if w.together}<span>Watch party</span>{/if}</span>
            {#if w.duration > 0}<span class="bar" class:paused={w.paused}><i style="width: {Math.min(100, (100 * w.position) / w.duration)}%"></i></span>{/if}
          </div>
          {#if !w.cast}
            <button class="btn small go" class:primary={!!w.party} disabled={watching.busy || (w.ask === 'no' && !w.party)} onclick={() => watching.ask(w)} title={w.ask === 'asked' && !w.party ? 'Take it back' : undefined}>
              {#if w.party}Join{:else if w.ask === 'asked'}<Icon name="check" size={16} />Asked{:else if w.ask === 'no'}Not now{:else}Ask to join{/if}
            </button>
          {/if}
        </div>
      {/each}
    </div>
  </section>
{/if}
{#if offering}
  <div transition:fold class="offer">
    <div class="panel">
      <span class="eye"><Icon name="eye" size={22} /></span>
      <span class="ot"><b>Show friends what you’re watching?</b><span class="dim">Only while it’s on, and only people you follow who follow you back. They can ask to join, and you can hide single titles.</span></span>
      <span class="ob"><button class="btn primary small" onclick={() => void watching.save({ on: true }).then((ok) => ok && app.notify('Friends see what you’re watching now. Turn it off under Edit my page.', 'good'))}>Turn on</button><button class="btn ghost small" onclick={never}>No thanks</button></span>
    </div>
  </div>
{/if}

<style>
  .now { margin: 0 0 22px; }
  h2 { margin: 0 var(--gutter) 10px; font-size: 19px; font-weight: 700; }
  .track { display: flex; gap: 12px; padding: 2px var(--gutter) 4px; }
  .one { flex: 0 0 min(390px, calc(100vw - var(--rail, 0px) - var(--gutter) * 2)); display: flex; align-items: center; gap: 13px; padding: 10px 12px 10px 10px; border-radius: var(--radius-lg); }
  .pic { flex: none; width: 58px; aspect-ratio: 2 / 3; border-radius: 7px; overflow: hidden; background: var(--panel-hi); }
  .t { flex: 1; min-width: 0; display: grid; gap: 3px; justify-items: start; }
  .t > * { max-width: 100%; }
  .who { display: flex; align-items: center; gap: 7px; min-width: 0; font-size: 13.5px; font-weight: 600; }
  .who > :global(.av + .av) { margin-left: -14px; }
  .who span:last-child, .t b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .t b { font-size: 16px; font-weight: 650; }
  .sub { font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub > span + span::before { content: '·'; margin: 0 5px; }
  .bar { width: 100%; height: 3px; margin-top: 4px; border-radius: 2px; overflow: hidden; background: rgba(var(--text-rgb), 0.16); }
  .bar i { display: block; height: 100%; background: var(--accent); }
  .bar.paused i { opacity: 0.5; }
  .go { flex: none; }
  .offer { padding: 0 var(--gutter) 18px; }
  .offer .panel { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; padding: 14px 16px; border-radius: var(--radius-lg); }
  .eye { color: var(--accent-text); display: grid; }
  .ot { flex: 1 1 260px; display: grid; gap: 3px; font-size: 15.5px; }
  .ot .dim { font-size: 13.5px; line-height: 1.4; }
  .ob { display: flex; gap: 6px; }
</style>
