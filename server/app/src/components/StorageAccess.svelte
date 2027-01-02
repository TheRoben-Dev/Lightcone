<script lang="ts">
  // What Lightcone may really do in each place it uses: every one is tried, and what's wrong comes
  // with the way to put it right, as a button where Lightcone can do it itself.
  import { onMount } from 'svelte';
  import { appear, fold } from '../lib/motion';
  import { app } from '../lib/store.svelte';
  import { copyText } from '../lib/clips.svelte';
  import { clock } from '../lib/i18n.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import { filesAt, storage, type Access, type Place, type Step } from '../lib/storage';
  import Icon from './Icon.svelte';

  let { onchange }: { onchange?: () => void } = $props();
  let access = $state.raw<Access | null>(null);
  let checking = $state(false);
  let fixing = $state('');
  let opened = $state<string | null>(null);
  let brand = $state(localStorage.getItem('lc-nas') ?? '');

  const wrong = (p: Place) => p.state !== 'ok';
  function take(a: Access) {
    access = a;
    opened ??= a.places.find((p) => wrong(p) && p.uses.length)?.path ?? null;
  }
  async function check() {
    checking = true;
    try {
      take(await storage.check());
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      checking = false;
    }
  }
  onMount(async () => {
    checking = true;
    const last = await storage.last().catch(() => null);
    if (last?.at) access = last;
    await check();
  });

  async function fix(p: Place, what: string, ask: string) {
    if (!confirm(ask)) return;
    fixing = p.path;
    try {
      const a = await storage.fix(p.path, what);
      access = a;
      const now = a.places.find((x) => x.path === p.path);
      if (what === 'share-read') app.notify('The share is read-only again.', 'good');
      else if (now && !wrong(now)) app.notify('Done. Lightcone can read and write there now.', 'good');
      else app.notify('That part worked, but something else still stands in the way. The steps are updated.');
      onchange?.();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      fixing = '';
    }
  }
  function pick(name: string) {
    brand = name;
    localStorage.setItem('lc-nas', name);
  }
  async function copy(cmd: string) {
    if (await copyText(cmd)) app.notify('Copied.', 'good');
  }

  const places = $derived(access?.places ?? []);
  const bad = $derived(places.filter((p) => wrong(p) && p.uses.length).length);
  const sum = $derived(
    !access?.at ? 'Trying every folder…'
    : bad === 0 ? 'Lightcone can read and write everywhere it needs to'
    : bad === 1 ? 'One folder needs attention' : `${bad} folders need attention`,
  );
  const about = (p: Place) => [
    p.uses.length ? p.uses.join(', ') : 'Not used by a library',
    p.source ? (p.kind === 'smb' ? p.source.replaceAll('/', '\\') : p.source) : p.kind === 'disk' ? 'On this server' : 'Network share',
    p.free != null ? `${fmtBytes(p.free)} free` : '',
  ].filter(Boolean).join(' · ');
</script>

{#snippet steps(list: Step[], numbered: boolean)}
  <svelte:element this={numbered ? 'ol' : 'ul'} class="steps" class:plain={!numbered}>
    {#each list as s}
      <li>
        <span>{s.text}</span>
        {#if s.cmd}<div class="cmd"><pre translate="no">{s.cmd}</pre><button class="btn ghost small" aria-label="Copy" title="Copy" onclick={() => copy(s.cmd!)}>Copy</button></div>{/if}
      </li>
    {/each}
  </svelte:element>
{/snippet}

<div class="group panel">
  <div class="srow">
    <span class="ico" class:bad={access?.at && bad > 0}><Icon name={access?.at && !bad ? 'check' : 'disk'} size={18} /></span>
    <span class="stext"><span class="wrap">{sum}</span><span class="dim small wrap">{access?.at ? `Checked at ${clock(new Date(access.at))}, by writing a small file in each and deleting it` : 'It writes a small file in each and deletes it again'}</span></span>
    <button class="btn ghost small" disabled={checking || !!fixing} onclick={check}><Icon name="refresh" size={16} />{checking ? 'Checking…' : 'Check again'}</button>
  </div>
  {#if access && !access.helper}
    <div transition:fold class="srow"><span class="wrap small">The helper on the server isn’t running or is older than this version, so Lightcone can’t see how shares are mounted. Update with <code>sudo lightcone-server update</code>, or look at <code>lightcone-server status</code>.</span></div>
  {/if}
  {#each places as p (p.path)}
    {@const on = opened === p.path}
    <div transition:fold class="place">
      <button class="srow head" aria-expanded={on} onclick={() => (opened = on ? '' : p.path)}>
        <span class="ico"><Icon name={p.kind === 'disk' ? 'folder' : 'wifi'} size={18} /></span>
        <span class="stext"><span class="wrap" translate="no">{p.path}</span><span class="dim small wrap">{about(p)}</span></span>
        {#key p.title}<span in:appear class="tag" class:bad={wrong(p) && p.uses.length > 0} class:soft={!wrong(p) || !p.uses.length}>{p.title}</span>{/key}
        <span class="chev" class:on><Icon name="forward" size={16} /></span>
      </button>
      {#if on}
        <div transition:fold class="more">
          <p>{p.text}</p>
          {#if p.steps.length}{@render steps(p.steps, p.steps.length > 1 && !p.guides.length)}{/if}
          {#if p.guides.length}
            {@const g = p.guides.find((x) => x.name === brand)}
            <div class="chips" role="radiogroup" aria-label="Your NAS">
              {#each p.guides as x (x.name)}<button class="chip" role="radio" aria-checked={brand === x.name} class:on={brand === x.name} onclick={() => pick(x.name)}>{x.name}</button>{/each}
            </div>
            {#if g}{#key g.name}<div in:appear>{@render steps(g.steps, true)}</div>{/key}{/if}
          {/if}
          <div class="acts">
            {#if p.fix}<button class="btn primary small" disabled={!!fixing || checking} onclick={() => fix(p, p.fix!.do, p.fix!.ask)}>{fixing === p.path ? 'Working on it…' : p.fix.label}</button>{/if}
            {#if p.state !== 'offline' && p.state !== 'slow' && p.read}<button class="btn ghost small" onclick={() => app.navigate(filesAt(p.path))}><Icon name="folder" size={16} />Look inside</button>{/if}
            {#if p.share && p.write}<button class="btn ghost small" disabled={!!fixing || checking} onclick={() => fix(p, 'share-read', `Connect ${p.share} again as read-only? Uploads, deleting and shrinking stop working there.`)}><Icon name="lock" size={16} />Make read-only</button>{/if}
          </div>
        </div>
      {/if}
    </div>
  {/each}
</div>

<style>
  .group .stext > span.wrap { white-space: normal; overflow-wrap: anywhere; line-height: 1.4; }
  .head { width: 100%; text-align: left; }
  .ico.bad { color: var(--bad); }
  .tag { flex: none; margin: 0; }
  .tag.soft { background: var(--panel-hi); color: var(--dim); }
  .chev { flex: none; display: grid; color: var(--dim); transition: transform 0.22s; }
  .chev.on { transform: rotate(90deg); }
  .more { padding: 0 16px 16px 60px; font-size: 15px; line-height: 1.5; }
  .more p { margin: 0 0 12px; }
  .steps { margin: 0 0 14px; padding-left: 20px; display: grid; gap: 10px; }
  .steps.plain { list-style: none; padding: 0; }
  .cmd { display: flex; align-items: flex-start; gap: 8px; margin-top: 6px; padding: 8px 8px 8px 12px; border-radius: var(--radius); background: var(--bg); }
  pre { flex: 1; min-width: 0; margin: 0; padding: 7px 0; font: 12.5px/1.6 ui-monospace, Menlo, monospace; white-space: pre-wrap; overflow-wrap: anywhere; user-select: text; }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
  .chip { min-height: 36px; padding: 0 14px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); color: var(--text); font: inherit; font-size: 14px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .acts { display: flex; flex-wrap: wrap; gap: 8px; }
  @media (max-width: 560px) { .more { padding-left: 16px; } .head { position: relative; flex-wrap: wrap; row-gap: 6px; padding-right: 40px; } .head .stext { flex: 1 1 70%; } .head .tag { margin-left: 44px; } .head .chev { position: absolute; right: 14px; top: 22px; } }
</style>
