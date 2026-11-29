import './app.css';
import { mount } from 'svelte';
import App from './App.svelte';
import { app } from './lib/store.svelte';
import { sound } from './lib/sound';
import { music } from './lib/music.svelte';

// iOS only lets audio start inside a user gesture: unlock the sound engine on the first touch.
window.addEventListener('pointerdown', () => sound.unlock(), { once: true, capture: true });
window.addEventListener('popstate', () => app.onPop());
const resize = () => {
  app.width = window.innerWidth;
  app.height = window.innerHeight;
};
window.addEventListener('resize', resize);
window.visualViewport?.addEventListener('resize', resize);
// A gamepad is very optional; note it so focus rings show.
window.addEventListener('gamepadconnected', () => (app.controller = true));

if ('serviceWorker' in navigator && window.isSecureContext) {
  // Service workers need a secure origin (https or localhost). Over plain LAN http the app still works,
  // it just doesn't open offline.
  navigator.serviceWorker?.register('/sw.js').catch(() => {});
}

if (import.meta.env.DEV) (window as unknown as Record<string, unknown>).__lc = { app, sound, music };

export default mount(App, { target: document.getElementById('app')! });
