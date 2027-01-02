<script lang="ts">
  // What the server does in the background: Jellyfin's tasks with when they run, and Lightcone's own.
  import { onMount } from 'svelte';
  import { appear, fold } from '../../lib/motion';
  import { get, post, put, del } from '../../lib/api';
  import { ago } from '../../lib/clips.svelte';
  import { clock, locale } from '../../lib/i18n.svelte';
  import { app } from '../../lib/store.svelte';
  import Icon from '../Icon.svelte';
  import Sheet from '../Sheet.svelte';

  type Time = { type: 'daily' | 'weekly' | 'interval' | 'startup'; at?: number | null; day?: number | null; every?: number | null; limit?: number | null };
  type Task = { id: string; key: string; name: string; about: string; group: string; careful?: string | null; state: 'idle' | 'running' | 'cancelling'; progress?: number | null; last?: { started?: string; ended?: string; result?: string; error?: string | null } | null; times: Time[] };
  type Job = { id: string; name: string; about: string; state: 'working' | 'waiting' | 'idle' | 'off'; detail?: string | null; progress?: number | null; enabled?: boolean | null; link?: string | null; canRun: boolean };
  type Answer = { tasks: Task[] | null; now: string; offset: number; own: Job[] };

  let all = $state<Answer | null>(null);
  let trouble = $state('');
  let busy = $state('');

  let asked = 0;
  async function load() {
    const mine = ++asked;
    try {
      const a = await get<Answer>('/api/admin/tasks');
      if (mine !== asked) return;
      all = a;
      trouble = '';
    } catch (e) {
      if (!all) trouble = (e as Error).message;
    }
  }
  const active = $derived(!!all?.tasks?.some((t) => t.state !== 'idle') || !!all?.own.some((j) => j.state === 'working'));
  onMount(() => {
    let timer: ReturnType<typeof setTimeout>, gone = false;
    const look = async () => {
      if (!document.hidden || !all) await load();
      if (!gone) timer = setTimeout(look, active || !all?.tasks ? 2000 : 8000);
    };
    void look();
    return () => { gone = true; clearTimeout(timer); };
  });

  async function run(id: string, what: () => Promise<unknown>) {
    busy = id;
    try {
      await what();
      await load();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = '';
    }
  }
  function start(t: Task) {
    if (t.careful && !confirm(t.careful)) return;
    void run(t.id, () => post(`/api/admin/tasks/${t.id}/run`));
  }
  const stop = (t: Task) => run(t.id, () => del(`/api/admin/tasks/${t.id}/run`));

  const groups = [
    { id: 'library', label: 'Library' },
    { id: 'upkeep', label: 'Upkeep' },
    { id: 'other', label: 'From plugins' },
  ];
  const running = $derived((all?.tasks ?? []).filter((t) => t.state !== 'idle'));

  // ---- in words
  const days = [0, 1, 2, 3, 4, 5, 6].map((d) => new Date(2023, 0, 1 + d).toLocaleDateString(locale(), { weekday: 'long' }));   // 1 January 2023 was a Sunday
  const time = (m: number) => clock(new Date(2023, 0, 1, Math.floor(m / 60), m % 60));
  const span = (m: number) => {
    const [n, what] = m % 1440 === 0 ? [m / 1440, 'day'] : m % 60 === 0 ? [m / 60, 'hour'] : [m, 'minute'];
    return n === 1 ? what : `${n} ${what}s`;
  };
  const say = (t: Time) =>
    t.type === 'daily' ? `every day at ${time(t.at ?? 0)}`
    : t.type === 'weekly' ? `every ${days[t.day ?? 0]} at ${time(t.at ?? 0)}`
    : t.type === 'interval' ? `every ${span(t.every ?? 0)}`
    : 'when Jellyfin starts';
  const plan = (t: Task) => {
    const s = t.times.map(say).join(', ');
    return s ? s[0].toUpperCase() + s.slice(1) : 'Only when you start it';
  };
  const last = (t: Task) =>
    !t.last?.ended ? 'Hasn’t run yet'
    : t.last.result === 'completed' ? `Ran ${ago(t.last.ended)}`
    : t.last.result === 'failed' ? `Failed ${ago(t.last.ended)}`
    : `Stopped before the end ${ago(t.last.ended)}`;
  const words: Record<Job['state'], string> = { working: 'Working', waiting: 'Waiting while someone is watching', idle: 'Not busy', off: 'Off' };
  const jobState = (j: Job) => (j.state === 'off' && j.enabled == null ? 'Paused' : words[j.state]);
  /** The server's clock isn't the one on this device. */
  const elsewhere = $derived(all && all.offset !== -new Date().getTimezoneOffset() ? all.now : '');

  // ---- when it runs
  type Line = { key: number; type: Time['type']; clock: string; day: number; every: number; limit: number };
  let editing = $state<{ task: Task; lines: Line[] } | null>(null);
  let keys = 0;
  const pad = (n: number) => String(n).padStart(2, '0');
  const line = (t: Time): Line => ({ key: ++keys, type: t.type, clock: `${pad(Math.floor((t.at ?? 180) / 60))}:${pad((t.at ?? 180) % 60)}`, day: t.day ?? 1, every: t.every ?? 1440, limit: t.limit ?? 0 });
  const edit = (t: Task) => (editing = { task: t, lines: t.times.map(line) });
  const offer = (list: number[], own: number) => (own && !list.includes(own) ? [...list, own].sort((a, b) => a - b) : list);
  async function save(e: Event) {
    e.preventDefault();
    const ed = editing;
    if (!ed) return;
    const times = ed.lines.map((l) => {
      const [h, m] = l.clock.split(':').map(Number);
      return {
        type: l.type,
        at: l.type === 'daily' || l.type === 'weekly' ? h * 60 + m : null,
        day: l.type === 'weekly' ? l.day : null,
        every: l.type === 'interval' ? l.every : null,
        limit: l.limit || null,
      };
    });
    busy = 'save';
    try {
      await put(`/api/admin/tasks/${ed.task.id}/times`, { times });
      editing = null;
      await load();
      app.notify('Saved', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = '';
    }
  }
</script>

{#snippet row(t: Task)}
  {@const on = t.state !== 'idle'}
  <div class="srow">
    <span class="stext">
      <span>{t.name}</span>
      <span class="dim small wrap">{t.about}</span>
      {#if on}<span transition:fold class="meter"><i style="width: {t.progress ?? 0}%"></i></span>{/if}
      <span class="small wrap" class:fail={!on && t.last?.result === 'failed'}>{t.state === 'cancelling' ? 'Stopping…' : on ? (t.progress ? `Running: ${Math.floor(t.progress)}%` : 'Running') : last(t)}</span>
      {#if !on && t.last?.result === 'failed' && t.last.error}<span class="dim small wrap" translate="no">{t.last.error}</span>{/if}
      <button class="when small" onclick={() => edit(t)} aria-label="Change when {t.name} runs"><Icon name="clock" size={14} /><span>{plan(t)}</span><span class="ch">Change</span></button>
    </span>
    {#if on}<button class="btn ghost small" disabled={busy === t.id || t.state === 'cancelling'} onclick={() => stop(t)} aria-label="Stop {t.name}"><Icon name="x" size={16} />Stop</button>
    {:else}<button class="btn ghost small" disabled={!!busy} onclick={() => start(t)} aria-label="Start {t.name}"><Icon name="play" size={16} />Start</button>{/if}
  </div>
{/snippet}

<div class="sp">
  <p class="dim lead">What the server does by itself, and when.</p>
  {#if trouble}<p transition:fold class="err">{trouble}</p>{/if}
  {#if all}
    {#if !all.tasks}
      <div transition:fold class="group panel"><div class="srow"><span class="ico"><Icon name="refresh" size={18} /></span><span class="stext"><span>Jellyfin isn’t answering right now</span><span class="dim small wrap">Its tasks show here as soon as it does.</span></span></div></div>
    {/if}
    {#if running.length}
      <h3 transition:fold>Running now</h3>
      <div transition:fold class="group panel">{#each running as t (t.id)}{@render row(t)}{/each}</div>
    {/if}

    <h3>Lightcone</h3>
    <div in:appear class="group panel">
      {#each all.own as j (j.id)}
        <div class="srow">
          <span class="stext">
            <span>{j.name}</span>
            <span class="dim small wrap">{j.about}</span>
            {#if j.progress != null && j.state !== 'off' && j.state !== 'idle'}<span transition:fold class="meter"><i style="width: {j.progress}%"></i></span>{/if}
            <span class="small wrap">{jobState(j)}{j.detail ? ` · ${j.detail}` : ''}</span>
          </span>
          {#if j.canRun && j.enabled}<button class="btn ghost small" disabled={!!busy} onclick={() => run(j.id, () => post(`/api/admin/jobs/${j.id}`, {}))}>Look again</button>{/if}
          {#if j.enabled != null}<button class="btn ghost small" disabled={!!busy} onclick={() => run(j.id, () => post(`/api/admin/jobs/${j.id}`, { enabled: !j.enabled }))}>{j.enabled ? 'Turn off' : 'Turn on'}</button>{/if}
          {#if j.link}<button class="btn ghost small" onclick={() => app.navigate(j.link!)} aria-label="Open {j.name}">Open</button>{/if}
        </div>
      {/each}
    </div>

    {#each groups as g (g.id)}
      {@const list = (all.tasks ?? []).filter((t) => t.group === g.id && t.state === 'idle')}
      {#if list.length}
        <h3 transition:fold>{g.label}</h3>
        <div transition:fold class="group panel">{#each list as t (t.id)}{@render row(t)}{/each}</div>
      {/if}
    {/each}
    {#if elsewhere}<p class="dim small note">{`Times are on the server’s clock, where it is ${elsewhere} now.`}</p>{/if}
  {/if}
</div>

<Sheet open={!!editing} onclose={() => (editing = null)} wide title={editing ? `When “${editing.task.name}” runs` : ''}>
  {#if editing}
    <form class="sp sheet" onsubmit={save}>
      {#each editing.lines as l (l.key)}
        <div transition:fold class="line">
          <label class="field"><span class="dim">Starts</span>
            <select class="input" bind:value={l.type}>
              <option value="daily">Every day</option>
              <option value="weekly">Every week</option>
              <option value="interval">Every so often</option>
              <option value="startup">When Jellyfin starts</option>
            </select>
          </label>
          {#if l.type === 'weekly'}<label class="field"><span class="dim">On</span><select class="input" bind:value={l.day}>{#each [1, 2, 3, 4, 5, 6, 0] as d}<option value={d}>{days[d]}</option>{/each}</select></label>{/if}
          {#if l.type === 'daily' || l.type === 'weekly'}<label class="field"><span class="dim">At</span><input class="input" type="time" bind:value={l.clock} required /></label>{/if}
          {#if l.type === 'interval'}<label class="field"><span class="dim">Every</span><select class="input" bind:value={l.every}>{#each offer([15, 30, 60, 120, 180, 360, 720, 1440, 2880, 10080], l.every) as m}<option value={m}>{span(m)}</option>{/each}</select></label>{/if}
          <label class="field"><span class="dim">Stop after</span><select class="input" bind:value={l.limit}><option value={0}>When it’s done</option>{#each offer([60, 120, 180, 240, 360, 480, 720], l.limit) as m}<option value={m}>{span(m)}</option>{/each}</select></label>
          <button type="button" class="btn ghost small" onclick={() => (editing!.lines = editing!.lines.filter((x) => x.key !== l.key))} aria-label="Remove this time" title="Remove"><Icon name="trash" size={16} /></button>
        </div>
      {:else}
        <p in:appear class="dim none">It only runs when you start it.</p>
      {/each}
      {#if elsewhere}<p class="dim small none">{`These are times on the server’s clock, where it is ${elsewhere} now.`}</p>{/if}
      <div class="btns">
        <button class="btn primary" disabled={busy === 'save'}>Save</button>
        <button type="button" class="btn" onclick={() => editing!.lines.push(line({ type: 'daily' }))}><Icon name="plus" size={18} />Add a time</button>
      </div>
    </form>
  {/if}
</Sheet>

<style>
  .lead { margin: 0 4px 14px; line-height: 1.45; }
  .wrap { white-space: normal; overflow-wrap: anywhere; line-height: 1.4; }
  .fail { color: var(--bad); }
  .note { margin: 0 4px; }
  .srow { padding-block: 12px; }
  .meter { margin: 4px 0; }
  .when { display: inline-flex; align-items: center; gap: 6px; max-width: 100%; min-height: 28px; text-align: left; color: var(--dim); }
  .when :global(svg) { flex: none; }
  .when .ch { color: var(--accent-text); font-weight: 600; }
  .when:hover .ch { text-decoration: underline; }
  .sheet { display: flex; flex-direction: column; gap: 14px; padding: 0 2px 4px; }
  .line { display: flex; flex-wrap: wrap; align-items: end; gap: 10px; }
  .line + .line { padding-top: 14px; border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .line .field { flex: 1 1 130px; width: auto; }
  select.input { appearance: auto; }
  .none { margin: 0; }
  @media (max-width: 560px) {
    .srow { flex-wrap: wrap; }
    .srow .stext { flex: 1 1 100%; }
  }
</style>
