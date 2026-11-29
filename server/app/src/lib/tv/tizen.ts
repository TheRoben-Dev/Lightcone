// Samsung TV (Tizen) adapter for the shared TV layer. The Tizen app (tizen/ in the repo) is a small
// local shell that hands the screen to this web app with ?tv=tizen; it can't inject anything before
// boot, so this file builds window.LightconeShell itself when it finds it is on a Samsung TV.
//
// - Remote keys: Tizen reports its own keyCodes (10009 Back, 10252 play/pause, 417/412 FF/RW,
//   403-406 colour keys). They are turned into the standard key values the TV layer listens for,
//   and Back into the 'lc:back' event.
// - Codecs: Samsung's player plays the server's HLS natively and opens MKV itself.
// - exit(): back to the shell (it offers Exit / Keep watching / Change server).
import { installShell } from './index';

type TizenKeyInput = { getSupportedKeys(): { name: string }[]; registerKey(n: string): void; registerKeyBatch?(n: string[]): void };
type TizenGlobal = { tvinputdevice?: TizenKeyInput; application?: { getCurrentApplication(): { exit(): void } } };

const KEYS: Record<number, string> = {
  10252: 'MediaPlayPause',
  415: 'MediaPlay',
  19: 'MediaPause',
  413: 'MediaStop',
  417: 'MediaFastForward',
  412: 'MediaRewind',
  10232: 'MediaTrackPrevious',
  10233: 'MediaTrackNext',
  403: 'ColorF0Red',
  404: 'ColorF1Green',
  405: 'ColorF2Yellow',
  406: 'ColorF3Blue',
  457: 'Info',
};
const BACK = 10009;
const REGISTER = ['MediaPlayPause', 'MediaPlay', 'MediaPause', 'MediaStop', 'MediaFastForward', 'MediaRewind',
  'MediaTrackPrevious', 'MediaTrackNext', 'ColorF0Red', 'ColorF1Green', 'ColorF2Yellow', 'ColorF3Blue', 'Info'];

/** True on a Samsung TV, or when opened by the Tizen shell (?tv=tizen, remembered by the TV layer). */
export function onTizen(): boolean {
  if (/Tizen/i.test(navigator.userAgent)) return true;
  if (new URLSearchParams(location.search).get('tv') === 'tizen') return true;
  try { return localStorage.getItem('lc.tv') === 'tizen'; } catch { return false; }
}

/** "Tizen 6.5" in the user agent; 0 when unknown (a desktop browser testing ?tv=tizen). */
function tizenVersion(): number {
  const m = /Tizen\s*(\d+(?:\.\d+)?)/i.exec(navigator.userAgent);
  return m ? Number(m[1]) : 0;
}

function registerKeys() {
  const input = (window as unknown as { tizen?: TizenGlobal }).tizen?.tvinputdevice;
  if (!input) return;
  try {
    const have = new Set(input.getSupportedKeys().map((k) => k.name));
    const names = REGISTER.filter((n) => have.has(n));
    if (input.registerKeyBatch) input.registerKeyBatch(names);
    else names.forEach((n) => input.registerKey(n));
  } catch { /* old firmware: arrows, OK and Back still arrive */ }
}

function onKey(e: KeyboardEvent) {
  if ((e as KeyboardEvent & { lcMapped?: boolean }).lcMapped) return;
  if (e.keyCode === BACK || e.key === 'XF86Back' || e.key === 'GoBack') {
    e.preventDefault();
    e.stopImmediatePropagation();
    window.dispatchEvent(new CustomEvent('lc:back'));
    return;
  }
  const key = KEYS[e.keyCode];
  if (!key || e.key === key) return;
  e.preventDefault();
  e.stopImmediatePropagation();
  const mapped = new KeyboardEvent(e.type, { key, code: key, bubbles: true, cancelable: true, repeat: e.repeat });
  (mapped as KeyboardEvent & { lcMapped?: boolean }).lcMapped = true;
  (e.target ?? window).dispatchEvent(mapped);
}

export function installTizen(): boolean {
  if (!onTizen()) return false;
  const shellVersion = new URLSearchParams(location.search).get('shell') ?? sessionStorage.getItem('lc.shell') ?? '';
  try { if (shellVersion) sessionStorage.setItem('lc.shell', shellVersion); } catch {}
  registerKeys();
  window.addEventListener('keydown', onKey, true);
  window.addEventListener('keyup', onKey, true);
  const v = tizenVersion();
  installShell({
    platform: 'tizen',
    version: shellVersion,
    exit() {
      // Back to the shell's "Leave Lightcone?" screen. If there's no shell behind us (a browser
      // test), fall back to closing the app outright.
      if (history.length > 1) history.back();
      else (window as unknown as { tizen?: TizenGlobal }).tizen?.application?.getCurrentApplication().exit();
    },
    caps() {
      // Samsung's own HLS pipeline (fMP4 from 2019 / Tizen 5 on) is lighter than hls.js on TV CPUs.
      // Unknown versions (desktop testing) keep the browser's own detection.
      return v >= 5 ? { hls: true, mkv: true } : v > 0 ? { mkv: true } : {};
    },
  });
  return true;
}
