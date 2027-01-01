<script lang="ts">
  // Turns notifications on for this device: comments, followers, votes, titles that arrived, and for
  // admins also requests. They come through while Lightcone is closed.
  import { appear, fold } from '../lib/motion';
  import { api, get, post, del } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import Toggle from './Toggle.svelte';
  import HttpsHelp from './HttpsHelp.svelte';

  const apple = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  const installed = matchMedia('(display-mode: standalone)').matches || !!(navigator as Navigator & { standalone?: boolean }).standalone;
  const works = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;

  let on = $state(false);
  let key = $state('');
  let busy = $state(false);
  let blocked = $state(works && Notification.permission === 'denied');

  const what = $derived(app.isAdmin ? 'Requests, comments, followers, votes and new accounts.' : 'Comments, followers, votes and titles you asked for.');
  const problem = $derived(
    !window.isSecureContext
      ? app.isAdmin
        ? 'Notifications need an https address for this server. Tailscale can make one.'
        : 'Notifications need the https address of this server. Ask the owner for it.'
      : apple && !installed
        ? 'On iPhone and iPad, add Lightcone to your Home Screen first (Share › Add to Home Screen), then turn this on in the app you get there.'
        : !works
          ? 'This browser can’t show notifications.'
          : blocked
            ? 'Notifications are blocked for Lightcone. Allow them in the device’s settings, then come back.'
            : '',
  );

  async function load() {
    try {
      const s = await get<{ key: string; on: boolean }>('/api/push');
      key = s.key;
      const sub = await (await navigator.serviceWorker.getRegistration())?.pushManager.getSubscription();
      on = s.on && !!sub && Notification.permission === 'granted';
    } catch {
      /* stays off */
    }
  }
  if (!tv.on && works && window.isSecureContext) load();

  const bytes = (s: string) => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), (c) => c.charCodeAt(0));

  async function change(want: boolean) {
    if (busy) return;
    busy = true;
    try {
      if (want) {
        // Asked for first, straight from the tap: Safari refuses it any later.
        const answer = await Notification.requestPermission();
        blocked = answer === 'denied';
        if (answer !== 'granted') return;
        const reg = await navigator.serviceWorker.ready;
        await (await reg.pushManager.getSubscription())?.unsubscribe();
        const sub = (await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes(key) })).toJSON();
        await post('/api/push', { endpoint: sub.endpoint, p256dh: sub.keys?.p256dh, auth: sub.keys?.auth });
        on = true;
      } else {
        await del('/api/push');
        await (await (await navigator.serviceWorker.getRegistration())?.pushManager.getSubscription())?.unsubscribe();
        on = false;
      }
    } catch (e) {
      app.notify((e as Error).message || 'Notifications couldn’t be turned on.', 'error');
    } finally {
      busy = false;
    }
  }
  async function test() {
    try {
      await post('/api/push/test');
      app.notify('Sent. It should show up in a moment.', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

{#if !tv.on}
  <div transition:fold class="group panel">
    {#if problem}
      <div in:appear class="why"><span>Notifications on this device</span><span class="dim">{problem}</span>{#if !window.isSecureContext && app.isAdmin}<HttpsHelp />{/if}</div>
    {:else}
      <Toggle label="Notifications on this device" hint={what} checked={on} onchange={change} />
      {#if on}<button transition:fold class="test" onclick={test}>Send a test notification</button>{/if}
    {/if}
  </div>
{/if}

<style>
  .why { display: flex; flex-direction: column; gap: 4px; padding: 14px 16px; font-size: 16px; font-weight: 500; }
  .why .dim { font-size: 13.5px; font-weight: 400; line-height: 1.45; }
  .test {
    width: 100%;
    min-height: 50px;
    padding: 0 16px;
    text-align: left;
    color: var(--accent-text);
    font-weight: 600;
    border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent);
  }
</style>
