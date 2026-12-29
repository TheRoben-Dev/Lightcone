<script lang="ts">
  // The music bar: above the tab bar on phones, along the bottom of the page on iPad. Tap it for
  // Now playing; the thin line on top is the track's progress.
  import { music } from '../lib/music.svelte';
  import { tileColor } from '../lib/themes';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  const t = $derived(music.current);
  const frac = $derived(music.duration ? Math.min(1, music.position / music.duration) : 0);

  function openNow() {
    sound.play('confirm');
    music.open = true;
  }
</script>

{#if t}
  <div class="mini glass-bar" role="region" aria-label="Now playing">
    <span class="line" style="transform: scaleX({frac})"></span>
    <button class="hit" onclick={openNow} aria-label="Open Now playing">
      <span class="art" style="--tile: {tileColor(t.parentTitle ?? t.title, app.theme)}">
        {#if t.poster}<img src={t.poster} alt="" />{:else}<Icon name="music" size={18} />{/if}
      </span>
      <span class="txt">
        <span class="tt" translate="no">{t.title}</span>
        <span class="ta" translate="no">{t.subtitle ?? t.parentTitle ?? ''}</span>
      </span>
    </button>
    <button class="ctl" onclick={() => music.toggle()} aria-label={music.playing ? 'Pause' : 'Play'}>
      {#if music.loading && !music.playing}<span class="spin"></span>{:else}<Icon name={music.playing ? 'pause' : 'play'} size={22} />{/if}
    </button>
    <button class="ctl" onclick={() => music.next()} aria-label="Next track"><Icon name="next" size={20} /></button>
  </div>
{/if}

<style>
  .mini {
    position: fixed;
    z-index: 45;
    left: calc(var(--rail, 0px) + 10px);
    right: 10px;
    bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 10px);
    display: flex;
    align-items: center;
    gap: 4px;
    height: 62px;
    padding: 0 6px 0 8px;
    border-radius: 18px;
    overflow: hidden;
    background: color-mix(in srgb, var(--panel) 78%, transparent);
    backdrop-filter: blur(24px) saturate(1.4);
    -webkit-backdrop-filter: blur(24px) saturate(1.4);
    border: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
    box-shadow: 0 12px 40px rgba(0, 0, 0, 0.45);
    animation: rise 0.45s cubic-bezier(0.2, 0.9, 0.25, 1.05);
  }
  :global(.size-regular) .mini,
  :global(.size-medium) .mini {
    left: calc(var(--rail, 0px) + var(--gutter, 20px));
    right: var(--gutter, 20px);
    max-width: 720px;
    margin: 0 auto;
  }
  @keyframes rise {
    from { transform: translateY(24px) scale(0.98); opacity: 0; }
  }
  .line {
    position: absolute;
    left: 0;
    right: 0;
    top: 0;
    height: 2px;
    background: var(--accent);
    transform-origin: left;
    transition: transform 0.25s linear;
  }
  .hit { flex: 1; min-width: 0; display: flex; align-items: center; gap: 12px; height: 100%; text-align: left; }
  .art {
    width: 46px;
    height: 46px;
    flex: none;
    display: grid;
    place-items: center;
    border-radius: 10px;
    overflow: hidden;
    background: linear-gradient(150deg, var(--tile), color-mix(in srgb, var(--tile) 40%, #000));
    color: rgba(255, 255, 255, 0.8);
  }
  .art img { width: 100%; height: 100%; object-fit: cover; }
  .txt { min-width: 0; display: flex; flex-direction: column; gap: 1px; }
  .tt, .ta { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .tt { font-weight: 600; font-size: 15px; }
  .ta { font-size: 13px; opacity: 0.6; }
  .ctl { width: 44px; height: 44px; flex: none; display: grid; place-items: center; border-radius: 50%; }
  .ctl:active { background: var(--panel-hi); }
  .spin { width: 18px; height: 18px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: sp 0.8s linear infinite; }
  @keyframes sp { to { transform: rotate(360deg); } }
</style>
