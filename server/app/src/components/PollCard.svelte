<script lang="ts">
  // "What can go?": an admin's question about what to remove. You tick what you can do without; nothing is deleted by voting.
  import { app, itemPath } from '../lib/store.svelte';
  import { clock, locale } from '../lib/i18n.svelte';
  import { notices, pollApi, type Poll, type SpaceTitle } from '../lib/notices.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { fmtBytes } from '../lib/uploads.svelte';
  import { openPerson } from '../lib/social.svelte';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import PollTimer from './PollTimer.svelte';
  import SpaceFacts from './SpaceFacts.svelte';

  let { poll }: { poll: Poll } = $props();
  // svelte-ignore state_referenced_locally
  let picked = $state<string[]>(poll.mine ?? []);
  let changing = $state(false);
  let busy = $state(false);
  const voting = $derived(poll.open && (!poll.mine || changing));
  const rows = $derived(voting ? poll.options : [...poll.options].sort((a, b) => (b.votes ?? 0) - (a.votes ?? 0) || b.size - a.size));
  const size = $derived(poll.options.filter((o) => picked.includes(o.id)).reduce((n, o) => n + o.size, 0));
  const all = $derived(poll.options.reduce((n, o) => n + o.size, 0));
  const ends = $derived(poll.ends ? new Date(poll.ends) : null);

  async function run(f: () => Promise<Poll>) {
    busy = true;
    try {
      notices.put(await f());
      changing = false;
    } catch (e) {
      app.notify((e as Error).message, 'error');
      void notices.refresh();
    } finally {
      busy = false;
    }
  }
  const vote = (ids: string[]) => run(() => pollApi.vote(poll.id, (picked = ids)));
  function tap(o: SpaceTitle) {
    if (voting) {
      if (!o.removed) picked = picked.includes(o.id) ? picked.filter((i) => i !== o.id) : [...picked, o.id];
    } else if (o.itemId && !o.removed) {
      app.notices = false;
      app.navigate(itemPath(o.itemId));
    }
  }
  function person() {
    app.notices = false;
    openPerson(poll.by);
  }
  async function drop() {
    if (!confirm('Delete this poll and its votes?')) return;
    try {
      await pollApi.drop(poll.id);
      await notices.refresh();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<section class="panel poll" transition:fold>
  <header>
    <button class="face" onclick={person} disabled={!poll.by.username} tabindex="-1" aria-hidden="true"><Avatar account={poll.by} size={38} /></button>
    <div>
      <h4 class="label">{poll.open ? 'Open poll' : 'How the vote went'}</h4>
      <span class="dim s"><button class="by" onclick={person} disabled={!poll.by.username} translate="no">{poll.by.name}</button>{' '}<span>wants to make room on the server</span></span>
    </div>
  </header>
  {#if poll.open && ends}<PollTimer asked={poll.asked} ends={poll.ends!} />{/if}
  {#if poll.message}<p class="msg" translate="no">{poll.message}</p>{/if}
  {#if voting}<p in:appear class="dim s hint">Tick everything you can do without. An admin decides in the end.</p>{/if}
  <ul use:flow>
    {#each rows as o (o.id)}
      <li>
        <button class="row" class:on={voting && picked.includes(o.id)} class:gone={o.removed} role={voting ? 'checkbox' : undefined} aria-checked={voting ? picked.includes(o.id) : undefined} disabled={busy || o.removed || (!voting && !o.itemId)} onclick={() => tap(o)}>
          <span class="pic">{#if o.poster}<Cover src={o.poster} />{/if}</span>
          <span class="txt">
            <span class="t" translate="no">{o.title}</span>
            <SpaceFacts t={o} />
            {#if !voting && o.votes != null}
              <span class="bar" in:appear><i style="width: {poll.voted ? (o.votes / poll.voted) * 100 : 0}%"></i></span>
            {/if}
          </span>
          {#if o.removed}<span in:appear class="n dim">Removed</span>
          {:else if voting}<span in:appear class="tick"><Icon name="check" size={16} stroke={3} /></span>
          {:else if o.votes != null}<span in:appear class="n">{o.votes === 1 ? '1 vote' : `${o.votes} votes`}</span>{/if}
        </button>
      </li>
    {/each}
  </ul>
  {#if voting}
    <div class="end">
      <span class="dim s">{picked.length ? `${fmtBytes(size)} of ${fmtBytes(all)}` : `${fmtBytes(all)} in all`}</span>
      <div class="btns">
        <button class="btn" disabled={busy} onclick={() => vote([])}>Keep everything</button>
        <button class="btn primary" disabled={busy || !picked.length} onclick={() => vote(picked)}>Vote</button>
      </div>
    </div>
  {:else}
    <div class="end">
      <span class="dim s"><span>{poll.voted} of {poll.voters} voted</span>{#if poll.open && !poll.mine?.length}<span>You keep everything</span>{/if}</span>
      <div class="btns">
        {#if poll.open}<button class="btn" disabled={busy} onclick={() => { picked = poll.mine ?? []; changing = true; }}>Change my vote</button>{/if}
      </div>
    </div>
  {/if}
  <footer class="dim s">
    {#if poll.open}{#if ends}<span>{`Ends ${ends.toLocaleDateString(locale(), { dateStyle: 'medium' })}, ${clock(ends)}`}</span>{/if}{:else}<span>Closed</span>{/if}
    {#if app.isAdmin}
      {#if poll.open}<div class="more"><button class="link" disabled={busy} onclick={() => run(() => pollApi.extend(poll.id, 1))}>Add a day</button><button class="link" disabled={busy} onclick={() => run(() => pollApi.extend(poll.id, 7))}>Add a week</button><button class="link" disabled={busy} onclick={() => run(() => pollApi.close(poll.id))}>Close now</button></div>
      {:else}<button class="link" disabled={busy} onclick={drop}>Delete the poll</button>{/if}
    {/if}
  </footer>
  {#if app.isAdmin && !poll.open && poll.options.some((o) => !o.removed)}<p class="dim s hint">To remove a title, open it here and press Edit. Delete is at the bottom.</p>{/if}
</section>

<style>
  .poll { padding: 14px; border-radius: var(--radius-lg); }
  header { display: flex; align-items: center; gap: 12px; }
  .face { flex: none; border-radius: 50%; }
  .by { font: inherit; color: inherit; font-weight: 650; }
  .face:disabled, .by:disabled { opacity: 1; }
  @media (hover: hover) { .by:not(:disabled):hover { color: var(--text); } }
  h4 { margin: 0; font-size: 16.5px; }
  .s { font-size: 13px; }
  .s > span + span::before { content: ' '; }
  .msg { margin: 10px 2px 0; font-size: 15px; line-height: 1.45; overflow-wrap: anywhere; }
  .hint { margin: 10px 2px 0; line-height: 1.45; }
  ul { list-style: none; margin: 10px 0 0; padding: 0; display: grid; gap: 6px; }
  .row { width: 100%; display: flex; align-items: center; gap: 12px; padding: 8px; border-radius: var(--radius); text-align: left; background: rgba(var(--text-rgb), 0.04); box-shadow: inset 0 0 0 1.5px transparent; transition: background-color 0.18s, box-shadow 0.18s; }
  .row:disabled { opacity: 1; }
  .row.on { background: color-mix(in srgb, var(--accent) 14%, transparent); box-shadow: inset 0 0 0 1.5px var(--accent); }
  @media (hover: hover) { .row:not(.on):not(:disabled):hover { background: rgba(var(--text-rgb), 0.08); } }
  .gone .pic, .gone .txt { opacity: 0.55; }
  .pic { flex: none; width: 46px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 1px; }
  .t { font-weight: 650; font-size: 15px; line-height: 1.25; overflow-wrap: anywhere; }
  .tick { flex: none; display: grid; place-items: center; width: 26px; height: 26px; border-radius: 8px; color: transparent; box-shadow: inset 0 0 0 1.5px var(--line); transition: background-color 0.18s, color 0.18s; }
  .on .tick { background: var(--accent); color: var(--on-accent); box-shadow: none; }
  .n { flex: none; font-size: 13.5px; font-weight: 650; font-variant-numeric: tabular-nums; }
  .n.dim { font-weight: 500; }
  .bar { display: block; height: 5px; margin-top: 5px; border-radius: 3px; background: rgba(var(--text-rgb), 0.1); overflow: hidden; }
  .bar i { display: block; height: 100%; border-radius: 3px; background: var(--accent); transition: width 0.45s cubic-bezier(0.22, 1, 0.36, 1); }
  .end { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 8px 12px; margin-top: 12px; }
  .btns { display: flex; gap: 8px; margin-left: auto; }
  .btns .btn { min-height: 40px; font-size: 14px; }
  footer { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; margin-top: 12px; }
  .more { display: flex; flex-wrap: wrap; gap: 4px 16px; }
  .link { min-height: 32px; color: var(--accent-text); font-weight: 600; }
</style>
