<script lang="ts">
  // What is being moved to another folder, how far it is, and how the last ones went. Nothing shows when there is none.
  import { onMount } from 'svelte';
  import { fold } from '../lib/motion';
  import { isOpen, moves, type MoveJob } from '../lib/moves.svelte';
  import { span } from '../lib/shrink.svelte';
  import { app } from '../lib/store.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Icon from './Icon.svelte';

  let { ondone }: { /** Another one is in its new place. */ ondone?: () => void } = $props();
  let all = $state(false);
  onMount(() => {
    let timer: ReturnType<typeof setTimeout>, gone = false, done: string[] | null = null;
    const look = async () => {
      try {
        if (!document.hidden) await moves.refresh();
        const now = moves.now?.jobs.filter((j) => j.state === 'done').map((j) => j.id) ?? [];
        if (done && now.some((id) => !done!.includes(id))) ondone?.();
        done = now;
      } catch {
        /* the next one */
      }
      if (!gone) timer = setTimeout(look, moves.busy ? 2000 : 15000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); };
  });
  // One that was just added is followed right away.
  const open = $derived((moves.now?.jobs ?? []).filter(isOpen));
  const ended = $derived((moves.now?.jobs ?? []).filter((j) => !isOpen(j)).reverse());
  const active = $derived(open.find((j) => j.state !== 'queued'));
  const waiting = $derived(open.filter((j) => j !== active));
  // Copied, and now it's Jellyfin's turn: the bar is how far that is, not a full one that seems stuck.
  const scan = $derived(active && (active.state === 'settling' || active.state === 'removing') ? moves.now?.scan : null);
  const part = $derived(active?.state === 'settling' ? (scan?.what === 'scan' ? scan.percent / 100 : 0) : active ? (active.size ? Math.min(1, active.done / active.size) : 1) : 0);
  const says = (j: MoveJob) =>
    moves.now?.steppedAside ? 'Waiting while someone is watching'
    : j.state === 'waiting' ? 'Copied. The original goes once nobody is watching.'
    : j.state === 'away' ? 'A disk or the NAS doesn’t answer. It goes on when that’s back.'
    : j.state === 'settling' ? (scan?.what === 'earlier' ? `Copied and checked. First Jellyfin finishes a scan that was already running (${scan.percent}%), then it looks for this one.`
      : 'Copied and checked. Jellyfin is scanning your libraries to add it in its new place, which can take several minutes. The original goes after that.')
    : j.state === 'removing' ? 'Taking away the original'
    : `Copying and checking: ${fmtBytes(j.done)} of ${fmtBytes(j.size)}`;
  async function run(what: () => Promise<void>) {
    try {
      await what();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const stopAll = () => confirm('Stop moving? What isn’t finished stays where it was.') && run(() => moves.cancel());
</script>

{#snippet way(j: MoveJob)}<span class="dim small way" translate="no">{j.from} → {j.to}</span>{/snippet}

{#if open.length || ended.length}
  <h3 transition:fold>Moving</h3>
  <div transition:fold class="group panel moves">
    {#if open.length}
      <div transition:fold class="now">
        <div class="top">
          <span class="stext">
            {#if active}<span translate="no">{active.title}</span>{@render way(active)}<span class="dim small"><span>{says(active)}</span>{#if active.left && !moves.now?.steppedAside}<span class="dot">{`About ${span(active.left)} left`}</span>{/if}</span>
            {:else}<span>Starting…</span>{/if}
          </span>
          {#if active && (active.state !== 'settling' || scan?.what === 'scan')}<b class="pct">{Math.floor(part * 100)}%</b>{/if}
        </div>
        <div class="bar" role="progressbar" aria-label="Progress" aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.floor(part * 100)}><i style="transform: scaleX({part})"></i></div>
        <div class="acts">
          <span class="dim small">{waiting.length ? `${waiting.length} more in the queue` : ''}</span>
          {#if active?.mayCancel}<button class="btn ghost small" onclick={() => run(() => moves.cancel([active!.id]))}><Icon name="x" size={16} />Cancel</button>{/if}
          {#if waiting.length}<button class="btn ghost small" onclick={stopAll}>Stop all</button>{/if}
        </div>
      </div>
      {#each waiting.slice(0, all ? undefined : 3) as j (j.id)}
        <div transition:fold class="srow">
          <span class="stext"><span translate="no">{j.title}</span><span class="dim small">{fmtBytes(j.size)}</span></span>
          <button class="btn ghost small" aria-label={`Take ${j.title} out of the queue`} onclick={() => run(() => moves.cancel([j.id]))}><Icon name="x" size={16} /></button>
        </div>
      {/each}
    {/if}
    {#each ended.slice(0, all ? undefined : 3) as j (j.id)}
      <div transition:fold class="srow">
        <span class="ico" class:good={j.state === 'done'} class:bad={j.state === 'failed'}><Icon name={j.state === 'done' ? 'check' : j.state === 'failed' ? 'x' : 'minus'} size={18} /></span>
        <span class="stext"><span translate="no">{j.title}</span>
          {#if j.state === 'done'}<span class="dim small"><span>{`Moved to ${j.to}`}</span></span>{#if j.note}<span class="small">{j.note}</span>{/if}
          {:else}<span class="dim small">{j.state === 'cancelled' ? 'Cancelled. It is where it was.' : j.error}</span>{/if}
        </span>
        {#if j.state !== 'done'}<button class="btn ghost small" onclick={() => run(() => moves.retry(j.id))}><Icon name="refresh" size={16} />Try again</button>{/if}
      </div>
    {/each}
    {#if waiting.length > 3 || ended.length > 3}<button transition:fold class="srow more" onclick={() => (all = !all)}>{all ? 'Show less' : 'Show all'}</button>{/if}
    {#if ended.length}<button transition:fold class="srow more" onclick={() => run(moves.clear)}>Clear what’s finished</button>{/if}
  </div>
{/if}

<style>
  .moves { margin-bottom: 16px; }
  .now { display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; padding: 14px 16px; }
  .top { display: flex; align-items: center; gap: 12px; }
  .pct { flex: none; font-variant-numeric: tabular-nums; }
  .bar { height: 6px; border-radius: 3px; overflow: hidden; background: var(--panel-hi); }
  .bar i { display: block; height: 100%; background: var(--accent); transform-origin: left; transition: transform 0.6s linear; }
  .acts { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
  .acts > span { flex: 1; }
  .dot::before { content: '·'; margin: 0 5px; }
  .good { color: var(--accent-text); }
  .bad { color: var(--bad); }
  .stext .small { white-space: normal; overflow-wrap: anywhere; line-height: 1.4; }
  .srow.more { justify-content: center; min-height: 48px; font-weight: 600; font-size: 14px; }
</style>
