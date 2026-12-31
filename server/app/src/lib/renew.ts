// After a server update a window that is still open runs the old app until it is loaded again. Web app
// windows on a Mac or a phone can stay open for days, so the app does that by itself: every answer from
// the server names the app it has now, and when that is another one the page loads again at a moment
// nobody notices: out of view, left alone for a while, or on the way to another page.
import { api, onAnswer } from './api';
import { clipQueue } from './clips.svelte';
import { music } from './music.svelte';
import { app } from './store.svelte';
import { uploads } from './uploads.svelte';

const ALONE = 2 * 60_000;
const TRIED = 'lc.renewed';
/** The build this page runs: the name of its own script. None on the development server. */
const mine = document.querySelector<HTMLScriptElement>('script[src*="/assets/index-"]')?.src.split('/').pop() ?? '';
let newer = '';
let touched = Date.now();

/** Loading again would take something away: a film, a song, an upload, an open dialog, half-typed words. */
function busy(leaving: boolean): boolean {
  if (!app.account || !app.settings || app.switching || app.playing || music.current || app.review) return true;
  if ([...uploads.list, ...clipQueue.list].some((u) => ['queued', 'uploading', 'sending', 'paused'].includes(u.state))) return true;
  if (document.querySelector('[role=dialog]:not([data-title])')) return true;
  if (document.activeElement?.matches('input, textarea, select, [contenteditable]')) return true;
  // A page with fields may hold choices that aren't saved yet. Leaving it is another matter.
  return !leaving && (app.here.name === 'add' || !!document.querySelector('main :is(input:not([type=range], [data-search]), textarea)'));
}

/** Once per build every ten minutes at most: a page that came from the device's own copy is still the old one. */
function reload(build: string, y: number): boolean {
  try {
    const [was, at] = (sessionStorage.getItem(TRIED) ?? '').split(' ');
    if (was === build && Date.now() - Number(at) < 10 * 60_000) return false;
    sessionStorage.setItem(TRIED, `${build} ${Date.now()}`);
  } catch {
    return false; // no memory of having tried: better old than reloading forever
  }
  app.keepPlace(y);
  location.reload();
  return true;
}

function tryNow() {
  if (!newer || busy(false)) return;
  if (document.hidden || Date.now() - touched > ALONE) reload(newer, window.scrollY);
}

export function keepNew() {
  if (!mine) return;
  onAnswer((res) => {
    const build = res.headers.get('x-lightcone-app');
    if (!build) return;
    newer = build === mine ? '' : build;
    if (newer) setTimeout(tryNow);
  });
  app.renew = (y) => !!newer && !busy(true) && reload(newer, y);
  for (const e of ['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart']) window.addEventListener(e, () => (touched = Date.now()), { capture: true, passive: true });
  const ask = () => void api.hello().catch(() => {});
  document.addEventListener('visibilitychange', () => (document.hidden ? tryNow() : ask()));
  window.addEventListener('focus', ask);
  setInterval(() => { if (!document.hidden) ask(); }, 5 * 60_000);
  setInterval(tryNow, 20_000);
  // A part of the old app (the player, say) that the server no longer has: only the new app can go on.
  window.addEventListener('vite:preloadError', (e) => {
    if (reload('missing', window.scrollY)) e.preventDefault();
  });
}
