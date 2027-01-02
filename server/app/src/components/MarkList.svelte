<script lang="ts">
  // What was left in the film up to here. Tap one to go there.
  import { fmtTime } from '../lib/api';
  import { names } from '../lib/house';
  import { marks } from '../lib/marks.svelte';
  import { appear, fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import HouseArt from './HouseArt.svelte';
  import Icon from './Icon.svelte';
  import Toggle from './Toggle.svelte';
  let { ongo }: { ongo: (at: number) => void } = $props();
</script>

<div class="group panel top"><Toggle label="Show friends’ reactions" hint="What people you follow left in films and episodes, at the moment they left it. Only on this device." checked={marks.on} onchange={(v) => marks.turn(v)} /></div>
{#if marks.passed.length}
  <ul>
    {#each marks.passed as m (m.id)}
      <li transition:fold>
        <button class="go" onclick={() => ongo(m.at)}>
          <span class="t">{fmtTime(m.at)}</span>
          <Avatar account={m.by} size={30} />
          <span class="w"><b translate="no">{m.by.name}</b>{#if m.kind === 'say'}<span translate="no">{m.text}</span>{/if}</span>
          {#if m.kind !== 'say'}<span class="art" role="img" aria-label={names[m.kind]}><HouseArt kind={m.kind} size={30} /></span>{/if}
        </button>
        {#if m.canDelete}<button class="x" onclick={() => marks.remove(m)} aria-label="Remove" title="Remove"><Icon name="trash" size={17} /></button>{/if}
      </li>
    {/each}
  </ul>
{:else}<p in:appear class="dim">Nothing so far. What people you follow left shows up here once you’ve passed it, and so does yours.</p>{/if}

<style>
  .top { margin-bottom: 12px; }
  ul { list-style: none; margin: 0; padding: 0; }
  li { display: flex; align-items: center; }
  .go { flex: 1; min-width: 0; display: flex; align-items: center; gap: 11px; min-height: 48px; padding: 7px 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .go:hover { background: rgba(var(--text-rgb), 0.07); } }
  .t { flex: none; min-width: 50px; color: var(--dim); font-size: 14px; font-variant-numeric: tabular-nums; }
  .w { flex: 1; min-width: 0; display: grid; font-size: 14.5px; line-height: 1.35; overflow-wrap: anywhere; }
  b { font-weight: 650; }
  .art { flex: none; }
  .x { flex: none; display: grid; place-items: center; width: 42px; height: 42px; color: var(--dim); }
  p { margin: 4px 4px 8px; line-height: 1.5; }
</style>
