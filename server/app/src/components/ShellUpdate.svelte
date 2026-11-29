<script lang="ts">
  // "A new version of the TV app is ready": shown once per launch when the shell found an update.
  // OK installs (the TV asks to confirm), Later hides it until the next launch.
  import { shellUpdates } from '../lib/tv/update.svelte';
  import { tv } from '../lib/tv';
  import Icon from './Icon.svelte';

  const u = $derived(shellUpdates.state);
  const name = $derived(tv.platform === 'androidtv' ? 'Lightcone for Android TV' : 'The Lightcone TV app');
</script>

{#if u?.available && !shellUpdates.dismissed && !u.checking}
  <div class="upd panel" role="dialog" aria-label="Update">
    <div class="beam" aria-hidden="true"></div>
    <span class="label kicker">Update ready</span>
    <p class="t">{name} {u.latest}</p>
    {#if u.notes}<p class="n dim">{u.notes.split('\n').filter(Boolean).slice(0, 3).join(' · ')}</p>{/if}
    {#if u.error}<p class="n err">{u.error}</p>{/if}
    <div class="b">
      <button class="btn primary" onclick={() => shellUpdates.install()} disabled={u.installing}>
        <Icon name="update" size={18} />{u.installing ? 'Downloading…' : 'Update now'}
      </button>
      <button class="btn ghost" aria-label="Close" onclick={() => (shellUpdates.dismissed = true)}>Later</button>
    </div>
  </div>
{/if}

<style>
  .upd {
    position: fixed;
    z-index: 110;
    right: calc(28px + var(--safe-right));
    bottom: calc(28px + var(--safe-bottom));
    width: min(420px, calc(100vw - 56px));
    padding: 20px 22px;
    display: flex;
    flex-direction: column;
    gap: 8px;
    overflow: hidden;
    box-shadow: 0 30px 80px rgba(0, 0, 0, 0.6);
    animation: rise 0.6s var(--ease) both;
  }
  @keyframes rise {
    from { opacity: 0; transform: translateY(24px) scale(0.98); }
  }
  /* A slow sweep of projector light across the card. */
  .beam {
    position: absolute;
    inset: -40% -10%;
    background: linear-gradient(105deg, transparent 35%, rgba(var(--accent-rgb), 0.16) 50%, transparent 65%);
    animation: sweep 3.6s var(--ease-in-out) infinite;
    pointer-events: none;
  }
  @keyframes sweep {
    from { transform: translateX(-60%); }
    to { transform: translateX(60%); }
  }
  :global(html.reduce-motion) .beam { animation: none; opacity: 0; }
  .kicker { color: var(--accent-text); font-size: 12px; letter-spacing: 0.14em; }
  .t { margin: 0; font-size: 20px; font-weight: 700; }
  .n { margin: 0; font-size: 14px; line-height: 1.4; }
  .err { color: var(--accent-text); }
  .b { display: flex; gap: 10px; margin-top: 6px; position: relative; }
</style>
