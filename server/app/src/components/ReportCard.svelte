<script lang="ts">
  // Under a report in an admin's notifications: who said what, how it was playing, and what to do with it.
  import { del, fmtTime, post } from '../lib/api';
  import { notices, type ReportInfo } from '../lib/notices.svelte';
  import { checkup } from '../lib/checkup.svelte';
  import { app } from '../lib/store.svelte';
  import { fold } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { r }: { r: ReportInfo } = $props();
  let busy = $state(false);
  const MODES: Record<string, string> = { direct: 'Direct play', remux: 'Direct stream', transcode: 'Converting', server: 'Converting' };
  const at = $derived(r.told.find((t) => t.position != null)?.position ?? null);

  async function done(how: () => Promise<unknown>, say: string) {
    busy = true;
    try {
      await how();
      app.notify(say, 'good');
      await notices.refresh();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  const checked = $derived(
    !r.check ? ''
    : r.check.busy ? 'Checking the file'
    : r.check.problems.length ? r.check.problems.join(' ')
    : !r.check.at ? ''
    : r.check.full ? 'The file plays from start to finish.'
    : 'The file opens and plays where the server looked.',
  );
  const checkAll = () => done(() => checkup.ask(r.check!.title, { files: r.check!.files, full: true }), 'It runs while nobody is watching.');
  function watch() {
    app.notices = false;
    // A little before, to see it happen.
    app.navigate(`/play/${encodeURIComponent(r.play!)}${at == null ? '' : `?start=${Math.max(0, Math.round(at) - 10)}`}`);
  }
</script>

<div class="rep" transition:fold>
  {#each r.told as t}
    <div class="one">
      {#if t.position != null || t.note || r.told.length > 1}<p>{#if t.position != null}<b class="at">{fmtTime(t.position)}</b>{/if}{#if r.told.length > 1}<b translate="no">{t.name}</b>{/if}{#if t.note}<span translate="no">{t.note}</span>{/if}</p>{/if}
      {#if t.error}<p class="dim s" translate="no">{t.error}</p>{/if}
      <p class="dim s facts">{#if t.device}<span translate="no">{t.device}</span>{/if}{#if t.mode}<span>{MODES[t.mode]}</span>{/if}{#if t.audio}<span><Icon name="audio" size={13} /><span translate="no">{t.audio}</span></span>{/if}{#if t.subtitle}<span><Icon name="subtitles" size={13} /><span translate="no">{t.subtitle}</span></span>{/if}</p>
    </div>
  {/each}
  {#if checked}<p transition:fold class="s check"><Icon name="checkup" size={14} /><span>{checked}</span></p>{/if}
  <div class="acts">
    {#if r.play}<button class="btn" onclick={watch}><Icon name="play" size={15} />{at == null ? 'Play it' : `Watch at ${fmtTime(at)}`}</button>{/if}
    <button class="btn primary" disabled={busy} onclick={() => done(() => post(`/api/admin/reports/${r.id}/fixed`), 'Marked as fixed')}>Fixed</button>
    {#if r.check && !r.check.busy && !r.check.full}<button class="btn ghost" disabled={busy} onclick={checkAll}>Check all of the file</button>{/if}
    <button class="btn ghost" disabled={busy} onclick={() => done(() => del(`/api/admin/reports/${r.id}`), 'Report dismissed')}>Dismiss</button>
  </div>
</div>

<style>
  .rep { display: grid; gap: 10px; padding: 0 20px 12px 62px; }
  .one { display: grid; gap: 3px; }
  p { margin: 0; font-size: 14px; line-height: 1.4; overflow-wrap: anywhere; }
  .at { font-variant-numeric: tabular-nums; }
  p > b { margin-right: 8px; }
  .s { font-size: 12.5px; }
  .check { display: flex; gap: 6px; align-items: flex-start; }
  .check :global(svg) { flex: none; margin-top: 2px; }
  .facts { display: flex; flex-wrap: wrap; gap: 2px 12px; }
  .facts > span { display: inline-flex; align-items: center; gap: 4px; }
  .acts { display: flex; flex-wrap: wrap; gap: 8px; }
  .acts .btn { min-height: 40px; padding: 0 14px; font-size: 14px; }
</style>
