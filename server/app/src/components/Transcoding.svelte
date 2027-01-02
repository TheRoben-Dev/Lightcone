<script lang="ts">
  // How the media server converts video for devices that can't play a file as it is.
  import { appear, fold } from '../lib/motion';
  import { get, put } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import Choice from './Choice.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';
  import Toggle from './Toggle.svelte';

  type Settings = { hardware: boolean; toneMapping: boolean; toneMethod: string; decode: string[]; encode: boolean; threads: number; throttle: boolean; tidy: boolean };
  /** Changes when the graphics chip does: that sets these to what fits it. */
  let { hardware }: { hardware: string } = $props();
  let t = $state<Settings | null>(null);
  let codecs = $state(false);
  $effect(() => {
    void hardware;
    get<Settings>('/api/admin/transcoding').then((r) => (t = r)).catch(() => {});
  });
  let saving = Promise.resolve();
  function save(change: Partial<Settings>) {
    if (!t) return;
    const before = $state.snapshot(t);
    t = { ...t, ...change };
    saving = saving.then(async () => {
      try {
        await put('/api/admin/transcoding', change);
      } catch (e) {
        t = before;
        app.notify((e as Error).message, 'error');
      }
    });
  }
  const kinds: [string, string, string?][] = [
    ['h264', 'H.264', 'Most films and shows'],
    ['hevc', 'HEVC (H.265)', 'Smaller files, 2015 and later'],
    ['hevc10', 'HEVC 10-bit', 'Nearly all 4K and HDR films'],
    ['vp9', 'VP9'],
    ['vp910', 'VP9 10-bit'],
    ['av1', 'AV1', 'Only recent graphics chips can'],
    ['mpeg2video', 'MPEG-2', 'DVDs'],
    ['vc1', 'VC-1', 'Older Blu-rays'],
    ['vp8', 'VP8'],
  ];
  const methods = [
    { value: 'bt2390', label: 'Balanced' },
    { value: 'hable', label: 'Keeps detail, a little darker' },
    { value: 'reinhard', label: 'Brighter' },
    { value: 'mobius', label: 'Keeps colors strong' },
  ];
  const threads = $derived([...new Set([0, 1, 2, 3, 4, 6, 8, t?.threads ?? 0])].sort((a, b) => a - b).map((v) => ({ value: v, label: v === 0 ? 'All of it' : v === 1 ? '1 thread' : `${v} threads` })));
  const on = $derived(kinds.filter(([id]) => t?.decode.includes(id)).length);
</script>

{#if t}
  {#if t.hardware}
    <Toggle label="Make the new video on the GPU too" hint="Off: the GPU reads the file and the processor does the rest. Better picture, much slower." checked={t.encode} onchange={(v) => save({ encode: v })} />
    <button transition:fold class="srow" onclick={() => (codecs = true)}><span class="stext"><span>What the GPU reads</span><span class="dim small">{on === kinds.length ? 'Every kind of video' : `${on} of ${kinds.length} kinds of video`}</span></span><Icon name="forward" size={16} /></button>
  {/if}
  <Toggle label="Tone mapping" hint="Right colors when an HDR film plays on a screen without HDR. Off, it looks gray and washed out." checked={t.toneMapping} onchange={(v) => save({ toneMapping: v })} />
  {#if t.toneMapping}<div transition:fold><Choice label="Tone mapping style" value={t.toneMethod} options={methods.some((m) => m.value === t!.toneMethod) ? methods : [...methods, { value: t.toneMethod, label: t.toneMethod }]} onchange={(v) => save({ toneMethod: v })} /></div>{/if}
  <Choice label="Processor for converting" value={t.threads} options={threads} onchange={(v) => save({ threads: v })} hint="Fewer threads leave more for the rest of the server." />
  <Toggle label="Take breaks" hint="Stops converting once it’s a few minutes ahead of the viewer." checked={t.throttle} onchange={(v) => save({ throttle: v })} />
  <Toggle label="Clean up while playing" hint="Removes converted pieces that were watched, so a long film doesn’t fill the system disk. Going far back takes a moment longer." checked={t.tidy} onchange={(v) => save({ tidy: v })} />
{/if}

<Sheet open={codecs} onclose={() => (codecs = false)} title="What the GPU reads">
  <p in:appear class="dim small note">Turn on only what the graphics chip can do. A film that won’t start after a change here is the sign that it can’t.</p>
  <div class="group panel">
    {#each kinds as [id, label, hint]}<Toggle {label} {hint} checked={!!t?.decode.includes(id)} onchange={(v) => save({ decode: v ? [...t!.decode, id] : t!.decode.filter((x) => x !== id) })} />{/each}
  </div>
</Sheet>

<style>
  .note { margin: 0 4px 12px; line-height: 1.45; }
</style>
