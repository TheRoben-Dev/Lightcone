import './app.css';
import { mount } from 'svelte';
import App from './App.svelte';
import { app } from './lib/store.svelte';
import { setLanguage } from './lib/i18n.svelte';
import { sound } from './lib/sound';
import './lib/tv/android';
import { tv, focus } from './lib/tv';
import { installTizen } from './lib/tv/tizen';
import { keepNew } from './lib/renew';
import { tiltCovers } from './lib/tilt';
import { shellUpdates } from './lib/tv/update.svelte';

// TV mode (Android TV, Tizen): a shell on window, ?tv=<platform>, or the remembered choice.
// The Tizen shell can't inject a LightconeShell before boot, so its adapter builds one here.
installTizen();
void setLanguage('auto');
tv.detect();
if (tv.on) {
  focus.init();
  shellUpdates.init();
}
import { notices } from './lib/notices.svelte';
import { messages } from './lib/messages.svelte';
import { music } from './lib/music.svelte';

// iOS only lets audio start inside a user gesture: unlock the sound engine on the first touch.
window.addEventListener('pointerdown', () => sound.unlock(), { once: true, capture: true });
history.scrollRestoration = 'manual';
keepNew();
if (!tv.on) tiltCovers();
window.addEventListener('popstate', () => app.onPop());
const resize = () => {
  // TVs lay the app out on a 1152-wide canvas whatever their CSS size (960 on most Android TV boxes,
  // 1920 on Tizen), so the 10-foot layout looks the same on every set.
  const zoom = tv.on ? window.innerWidth / 1152 : 1;
  if (tv.on) {
    const st = document.documentElement.style as CSSStyleDeclaration & { zoom: string };
    st.zoom = zoom === 1 ? '' : String(zoom);
    // Chromium zooms vh / dvh too: full-height layouts divide by this to fill the screen exactly.
    st.setProperty('--tv-zoom', String(zoom));
  }
  app.width = window.innerWidth / zoom;
  app.height = window.innerHeight / zoom;
};
resize();
window.addEventListener('resize', resize);
window.visualViewport?.addEventListener('resize', resize);
// A gamepad is very optional; note it so focus rings show.
window.addEventListener('gamepadconnected', () => (app.controller = true));

if ('serviceWorker' in navigator && window.isSecureContext) {
  // Service workers need a secure origin (https or localhost). Over plain LAN http the app still works,
  // it just doesn't open offline.
  navigator.serviceWorker?.register('/sw.js').catch(() => {});
  // On the Home Screen or in the Dock: ask the browser not to clear the covers kept on this device.
  if (matchMedia('(display-mode: standalone)').matches) void navigator.storage?.persist?.().catch(() => {});
  // A tapped notification opens its page in the window that is already there.
  navigator.serviceWorker?.addEventListener('message', (e) => {
    if (e.data?.type === 'open' && e.data.path === '/requests') notices.tab = 'requests';
    if (e.data?.type === 'open' && (e.data.path === '/notifications' || e.data.path === '/requests')) { app.chat = null; app.notices = true; }
    else if (e.data?.type === 'open' && /^\/messages(\/|$)/.test(e.data.path)) messages.open(decodeURIComponent(e.data.path.split('/')[2] ?? ''));
    else if (e.data?.type === 'open' && typeof e.data.path === 'string' && e.data.path.startsWith('/')) app.navigate(e.data.path);
  });
}

if (import.meta.env.DEV) (window as unknown as Record<string, unknown>).__lc = { app, sound, music };

const root = mount(App, { target: document.getElementById('app')! });
app.takePlace();
// Loading the page again by hand keeps the spot too.
window.addEventListener('pagehide', (e) => { if (!e.persisted && !app.playing) app.keepPlace(window.scrollY); });
export default root;
