<script lang="ts">
  // The logs of Jellyfin and of Lightcone, newest first, so nobody needs a terminal for them.
  import { onMount } from 'svelte';
  import { appear, fold } from '../../lib/motion';
  import { get } from '../../lib/api';
  import { copyText } from '../../lib/clips.svelte';
  import { locale } from '../../lib/i18n.svelte';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Icon from '../Icon.svelte';

  type Entry = { day?: string | null; time?: string | null; level: 'info' | 'warn' | 'error'; from?: string | null; text: string; more?: string | null };
  type Log = { entries: Entry[]; total: number; problems: number; from: 'file' | 'docker' };

  let which = $state<'jellyfin' | 'lightcone'>('jellyfin');
  let file = $state('');
  let level = $state<'all' | 'problems'>('all');
  let q = $state('');
  let files = $state<{ name: string; size: number; changed?: string | null }[]>([]);
  let log = $state.raw<Log | null>(null);
  let trouble = $state('');
  let shown = $state(100);
  let open = $state<string[]>([]);

  const query = $derived(new URLSearchParams({ ...(which === 'jellyfin' && file ? { file } : {}), ...(level === 'problems' ? { level } : {}), ...(q.trim() ? { q: q.trim() } : {}) }).toString());
  let asked = 0;
  async function load() {
    const mine = ++asked;
    try {
      const l = await get<Log>(`/api/admin/logs/${which}?${query}`);
      if (mine !== asked) return;
      log = l;
      trouble = '';
    } catch (e) {
      if (mine !== asked) return;
      log = null;
      trouble = (e as Error).message;
    }
  }
  $effect(() => {
    void which, query;
    const t = setTimeout(load, q ? 250 : 0);
    return () => clearTimeout(t);
  });
  onMount(() => {
    get<typeof files>('/api/admin/logs/files').then((f) => (files = f)).catch(() => {});
    // An old file doesn't change, and someone who is reading an entry wants it to stay where it is.
    const timer = setInterval(() => { if (!document.hidden && !open.length && !(which === 'jellyfin' && file)) void load(); }, 5000);
    return () => clearInterval(timer);
  });
  function pick(w: typeof which) {
    which = w;
    file = '';
    log = null;
    open = [];
    shown = 100;
  }

  const rows = $derived.by(() => {
    const n = new Map<string, number>();
    return (log?.entries ?? []).map((e) => {
      const k = `${e.day} ${e.time} ${e.text}`;
      n.set(k, (n.get(k) ?? 0) + 1);
      return { ...e, key: `${k} ${n.get(k)}` };
    }).reverse();
  });
  const today = new Date().toLocaleDateString('sv-SE');   // as in the log: 2027-01-02
  const stamp = (e: Entry) => [e.day && e.day !== today ? new Date(`${e.day}T12:00`).toLocaleDateString(locale(), { day: 'numeric', month: 'short' }) : '', e.time].filter(Boolean).join(' ');
  const name = (f: string) => {
    const d = /^log_(\d{4})(\d\d)(\d\d)(?:_(\d+))?\.log$/.exec(f);
    return d ? new Date(+d[1], +d[2] - 1, +d[3]).toLocaleDateString(locale(), { weekday: 'short', day: 'numeric', month: 'short' }) + (d[4] ? `, part ${+d[4] + 1}` : '') : f.replace(/^FFmpeg\./, 'Converting: ').replace(/\.log$/, '');
  };
  async function copy() {
    const text = rows.slice(0, shown).reverse().map((e) => [`${e.day ?? ''} ${e.time ?? ''} ${e.level.toUpperCase()} ${e.from ? e.from + ': ' : ''}${e.text}`.trim(), e.more].filter(Boolean).join('\n')).join('\n');
    if (await copyText(text)) app.notify('Copied', 'good');
  }
</script>

<div class="sp">
  <div class="seg" role="radiogroup" aria-label="Log of">
    <button role="radio" aria-checked={which === 'jellyfin'} class:on={which === 'jellyfin'} onclick={() => pick('jellyfin')}>Jellyfin</button>
    <button role="radio" aria-checked={which === 'lightcone'} class:on={which === 'lightcone'} onclick={() => pick('lightcone')}>Lightcone</button>
  </div>
  <div class="tools">
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search the log" aria-label="Search the log" bind:value={q} /></label>
    {#if which === 'jellyfin' && files.length > 1}
      <select class="input file" aria-label="Which file" bind:value={file}>
        <option value="">Newest</option>
        {#each files as f (f.name)}<option value={f.name}>{name(f.name)} ({fmtBytes(f.size)})</option>{/each}
      </select>
    {/if}
  </div>
  <div class="bar">
    <div class="seg" role="radiogroup" aria-label="Show">
      <button role="radio" aria-checked={level === 'all'} class:on={level === 'all'} onclick={() => (level = 'all')}>Everything</button>
      <button role="radio" aria-checked={level === 'problems'} class:on={level === 'problems'} onclick={() => (level = 'problems')}>Problems{log?.problems ? ` (${log.problems.toLocaleString(locale())})` : ''}</button>
    </div>
    <button class="btn small" onclick={copy} disabled={!rows.length}>Copy</button>
    <a class="btn small" href="/api/admin/logs/{which}/download{which === 'jellyfin' && file ? `?file=${encodeURIComponent(file)}` : ''}" download><Icon name="download" size={16} />Save</a>
  </div>

  {#if trouble}<p in:appear class="err">{trouble}</p>{/if}
  {#if log?.from === 'docker'}<p transition:fold class="dim small note">Jellyfin isn’t answering, so this is what Docker kept of its log.</p>{/if}
  {#if log}
    <div in:appear class="group panel log">
      {#each rows.slice(0, shown) as e (e.key)}
        {@const on = open.includes(e.key)}
        <div class="e {e.level}">
          <span class="h small"><span class="t">{stamp(e)}</span>{#if e.level !== 'info'}<span class="tag" class:bad={e.level === 'error'} class:warn={e.level === 'warn'}>{e.level === 'error' ? 'Error' : 'Warning'}</span>{/if}{#if e.from}<span class="from" translate="no">{e.from}</span>{/if}</span>
          <span class="x" translate="no">{e.text}</span>
          {#if e.more}
            <button class="m small" aria-expanded={on} onclick={() => (open = on ? open.filter((k) => k !== e.key) : [...open, e.key])}>{on ? 'Hide details' : 'Details'}</button>
            {#if on}<pre transition:fold translate="no">{e.more}</pre>{/if}
          {/if}
        </div>
      {:else}
        <p class="dim none">{q.trim() ? 'Nothing matches.' : level === 'problems' ? 'No problems in this log.' : 'This log is empty.'}</p>
      {/each}
    </div>
    {#if rows.length > shown}<button class="btn ghost" onclick={() => (shown += 150)}>Show more</button>
    {:else if log.total > rows.length}<p class="dim small note">{`These are the newest ${rows.length} of ${log.total.toLocaleString(locale())}. Search to find older ones, or save the whole log.`}</p>{/if}
  {/if}
  <p class="dim small note">Keys and passwords are left out, so you can show a log to someone who helps you.</p>
</div>

<style>
  .tools, .bar { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-top: 10px; }
  .bar { margin-bottom: 14px; }
  .bar .seg { flex: 1 1 220px; width: auto; }
  .find { position: relative; flex: 1 1 200px; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 13px; top: 13px; pointer-events: none; }
  .find .input { min-height: 44px; padding-left: 40px; color: var(--text); font-size: 16px; }
  .file { flex: 0 1 220px; min-height: 44px; appearance: auto; }
  .e { display: flex; flex-direction: column; gap: 3px; padding: 10px 14px; align-items: flex-start; }
  .h { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; color: var(--dim); font-variant-numeric: tabular-nums; }
  .h .tag { margin-left: 0; }
  .x { font-size: 14px; line-height: 1.4; overflow-wrap: anywhere; white-space: pre-wrap; }
  .e.error .x { color: var(--bad); }
  .m { min-height: 28px; color: var(--accent-text); font-weight: 600; }
  pre { margin: 0; width: 100%; max-height: 320px; overflow: auto; font: 12px/1.45 ui-monospace, SFMono-Regular, Menlo, monospace; white-space: pre-wrap; overflow-wrap: anywhere; color: var(--dim); }
  .note { margin: 0 4px 12px; line-height: 1.45; }
  .none { margin: 0; padding: 18px 16px; }
  @media (max-width: 560px) { .bar .seg { flex-basis: 100%; } }
</style>
