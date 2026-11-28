<script lang="ts">
  // First visit on a device: enter the pairing code from the server. Nothing else is stored here.
  import { api } from '../lib/api';
  import { sound } from '../lib/sound';

  let { firstDevice, onpaired }: { firstDevice: boolean; onpaired: () => void } = $props();
  let digits = $state(['', '', '', '', '', '']);
  let error = $state('');
  let busy = $state(false);
  let inputs: HTMLInputElement[] = [];
  const guessName = () => {
    const ua = navigator.userAgent;
    if (/iPad|Macintosh/.test(ua) && navigator.maxTouchPoints > 1) return 'iPad';
    if (/iPhone/.test(ua)) return 'iPhone';
    if (/Android/.test(ua)) return 'Android';
    if (/Mac/.test(ua)) return 'Mac';
    if (/Windows/.test(ua)) return 'Windows PC';
    return 'Browser';
  };
  let name = $state(guessName());

  function onInput(i: number, e: Event) {
    const v = (e.target as HTMLInputElement).value.replace(/\D/g, '');
    if (v.length > 1) {
      // Pasted or autofilled: spread the digits.
      v.slice(0, 6).split('').forEach((d, j) => (digits[j] = d));
      inputs[Math.min(5, v.length - 1)]?.focus();
    } else {
      digits[i] = v;
      if (v && i < 5) inputs[i + 1]?.focus();
    }
    error = '';
    if (digits.every((d) => d)) submit();
  }
  function onKey(i: number, e: KeyboardEvent) {
    if (e.key === 'Backspace' && !digits[i] && i > 0) inputs[i - 1]?.focus();
  }
  async function submit() {
    if (busy) return;
    busy = true;
    try {
      await api.pair(digits.join(''), name);
      sound.unlock();
      sound.play('success');
      onpaired();
    } catch (e) {
      error = (e as Error).message;
      digits = ['', '', '', '', '', ''];
      inputs[0]?.focus();
    } finally {
      busy = false;
    }
  }
</script>

<main class="pair">
  <div class="card panel">
    <div class="logo"></div>
    <h1 class="label">Lightcone</h1>
    <p class="dim">
      {#if firstDevice}
        Enter the pairing code printed when the server started. Lost it? Run <code>lightcone-web pair</code> on the server.
      {:else}
        Enter a pairing code: from Settings › Devices on a paired device, or <code>lightcone-web pair</code> on the server.
      {/if}
    </p>
    <div class="code" class:shake={!!error}>
      {#each digits as d, i}
        <input
          bind:this={inputs[i]}
          value={d}
          inputmode="numeric"
          autocomplete={i === 0 ? 'one-time-code' : 'off'}
          maxlength={i === 0 ? 6 : 1}
          oninput={(e) => onInput(i, e)}
          onkeydown={(e) => onKey(i, e)}
          aria-label="Digit {i + 1}"
        />
      {/each}
    </div>
    {#if error}<p class="err">{error}</p>{/if}
    <label class="name">
      <span class="dim label">This device</span>
      <input class="input" bind:value={name} maxlength="60" />
    </label>
    <p class="fine dim">Your Plex and Jellyfin sign-ins stay on the server. This device only keeps a pairing key.</p>
  </div>
</main>

<style>
  .pair {
    position: relative;
    z-index: 1;
    min-height: 100dvh;
    display: grid;
    place-items: center;
    padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom));
  }
  .card {
    width: min(420px, 100%);
    padding: 32px 26px 26px;
    text-align: center;
    background: color-mix(in srgb, var(--panel) 80%, transparent);
    backdrop-filter: blur(20px);
    -webkit-backdrop-filter: blur(20px);
    animation: rise 0.7s var(--ease) both;
  }
  .logo {
    width: 72px;
    height: 72px;
    margin: 0 auto 14px;
    border-radius: 18px;
    background: url('/icons/icon.svg') center / cover;
    box-shadow: 0 0 60px rgba(255, 179, 71, 0.25);
  }
  h1 {
    margin: 0 0 8px;
    font-size: 28px;
    letter-spacing: 0.16em;
    font-weight: 800;
  }
  p {
    line-height: 1.45;
    font-size: 15px;
  }
  code {
    font-family: ui-monospace, Menlo, monospace;
    font-size: 13px;
    padding: 2px 6px;
    border-radius: 6px;
    background: var(--panel-hi);
    color: var(--text);
  }
  .code {
    display: flex;
    gap: 8px;
    justify-content: center;
    margin: 22px 0 8px;
  }
  .code input {
    width: 46px;
    height: 58px;
    text-align: center;
    font-size: 26px;
    font-weight: 700;
    border-radius: var(--radius);
    background: var(--bg);
    border: 1px solid var(--line);
    outline: none;
    transition: border-color 0.2s, box-shadow 0.2s;
  }
  .code input:focus {
    border-color: var(--accent);
    box-shadow: 0 0 0 4px rgba(var(--accent-rgb), 0.18);
  }
  .shake {
    animation: shake 0.4s;
  }
  @keyframes shake {
    20%, 60% { transform: translateX(-8px); }
    40%, 80% { transform: translateX(8px); }
  }
  .err {
    color: var(--bad);
    margin: 4px 0 0;
  }
  .name {
    display: grid;
    gap: 6px;
    text-align: left;
    margin-top: 18px;
    font-size: 13px;
  }
  .fine {
    font-size: 12.5px;
    margin: 16px 0 0;
  }
</style>
