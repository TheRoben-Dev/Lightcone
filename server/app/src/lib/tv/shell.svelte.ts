// TV mode: the same app driven by a TV remote. A TV shell (the Android TV APK, the Tizen .wgt) declares
// itself as window.LightconeShell before the app boots, or an adapter builds one from ?tv=<platform>
// and calls installShell() from main.ts. Everything TV-specific in the app keys off tv.on.
//
// Contract (shared by every shell):
//   window.LightconeShell = {
//     platform: 'androidtv' | 'tizen' | string,
//     version?: string,                 // the shell's own version (shown in Settings > About)
//     exit?(): void,                    // Back at the root: leave the app
//     caps?(): Partial<DeviceCaps>,     // what the native player decodes, merged over detection
//     player?: NativePlayer,            // optional native video under a transparent page
//     update?: ShellUpdater,            // optional self-update of the shell
//     settings?(): void,                // optional: open the shell's own settings (server address etc.)
//   }
// Remote keys arrive as standard KeyboardEvent key values: ArrowUp/Down/Left/Right, Enter,
// MediaPlayPause, MediaPlay, MediaPause, MediaStop, MediaFastForward, MediaRewind,
// MediaTrackNext/Previous, ContextMenu, ChannelUp/Down, ColorF0Red..ColorF3Blue, digits.
// Back arrives as window CustomEvent 'lc:back' (or the Escape / GoBack / BrowserBack keys).
import type { DeviceCaps } from '../api';

export interface NativeState {
  position: number;
  duration: number;
  buffered: number;
  paused: boolean;
  /** idle | buffering | ready | ended */
  state: string;
  width: number;
  height: number;
  error?: string | null;
}

export interface NativeTrack { kind: 'audio' | 'text'; id: string; label: string; language?: string | null; selected: boolean }

/** A native player drawn under the (transparent) page. Events come back as window 'lc:native' CustomEvents with a NativeState detail plus { type }. */
export interface NativePlayer {
  open(url: string, start: number, opts?: { subtitleUrl?: string | null; subtitleMime?: string | null; title?: string; audioOrder?: number | null; textOrder?: number | null }): void;
  play(): void;
  pause(): void;
  seek(seconds: number): void;
  stop(): void;
  /** Picks the n-th audio stream of the file (0-based, in file order), or the n-th text stream (-1 = off). */
  selectAudio?(order: number): void;
  selectText?(order: number): void;
  setFill?(fill: boolean): void;
  state(): NativeState | string;
}

export interface ShellUpdater {
  check(): Promise<{ current: string; latest?: string | null; available: boolean; notes?: string | null; test: boolean }> | string;
  install(): void;
  channel?(test?: boolean): boolean;
}

export interface LightconeShell {
  platform: string;
  version?: string;
  exit?(): void;
  caps?(): Partial<DeviceCaps> | string;
  player?: NativePlayer;
  update?: ShellUpdater;
  settings?(): void;
}

declare global {
  interface Window {
    LightconeShell?: LightconeShell;
  }
}

const KEY = 'lc.tv';

class Tv {
  on = $state(false);
  platform = $state('');
  shell = $state<LightconeShell | null>(null);

  /** Turns TV mode on from a shell already on window, ?tv=<platform>, or the remembered choice. */
  detect() {
    const q = new URLSearchParams(location.search).get('tv');
    if (q === 'off' || q === '0') {
      try { localStorage.removeItem(KEY); } catch { /* private mode */ }
    } else if (q) {
      try { localStorage.setItem(KEY, q); } catch { /* private mode */ }
    }
    if (window.LightconeShell) return this.install(window.LightconeShell);
    let saved: string | null = null;
    try { saved = localStorage.getItem(KEY); } catch { /* private mode */ }
    const platform = q && q !== 'off' && q !== '0' ? q : saved;
    if (platform) this.install({ platform: platform === '1' ? 'tv' : platform });
  }

  install(shell: LightconeShell) {
    window.LightconeShell = shell;
    this.shell = shell;
    this.platform = shell.platform;
    this.on = true;
    const html = document.documentElement;
    html.classList.add('tv', `tv-${shell.platform}`);
    if (shell.player) html.classList.add('tv-native');
  }

  /** The shell's caps (some shells hand JSON strings across the bridge). */
  caps(): Partial<DeviceCaps> {
    const c = this.shell?.caps?.();
    if (!c) return {};
    if (typeof c === 'string') {
      try { return JSON.parse(c); } catch { return {}; }
    }
    return c;
  }

  exit() {
    if (this.shell?.exit) this.shell.exit();
    else history.back();
  }
}

export const tv = new Tv();

/** For shells that can't inject before boot: build the shell object and hand it over from main.ts. */
export function installShell(shell: LightconeShell) {
  tv.install(shell);
}

/** Parses a value that may cross a native bridge as JSON text. */
export function unwrap<T>(v: T | string): T | null {
  if (typeof v !== 'string') return v;
  try { return JSON.parse(v) as T; } catch { return null; }
}
