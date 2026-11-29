// The Android TV / Google TV shell (androidtv/ in this repo) adds window.LightconeAndroid, a native
// bridge that only passes strings and numbers. This builds window.LightconeShell from it before the
// app boots, so the rest of the app only knows the shared contract in ./shell.svelte.ts.
import type { LightconeShell, NativePlayer, ShellUpdater } from './shell.svelte';

interface AndroidBridge {
  version(): string;
  exit(): void;
  caps(): string;
  settings(): void;
  playerOpen(url: string, start: number, opts: string): void;
  playerPlay(): void;
  playerPause(): void;
  playerSeek(seconds: number): void;
  playerStop(): void;
  playerAudio(order: number): void;
  playerText(order: number): void;
  playerFill(fill: boolean): void;
  playerState(): string;
  updateCheck(): void;
  updateState(): string;
  updateInstall(): void;
  updateChannel(test: string): boolean;
}

declare global {
  interface Window {
    LightconeAndroid?: AndroidBridge;
  }
}

type UpdateState = { current: string; latest?: string | null; available: boolean; notes?: string | null; test: boolean; checking?: boolean; error?: string | null };

const b = window.LightconeAndroid;
if (b && !window.LightconeShell) {
  const player: NativePlayer = {
    open: (url, start, opts) => b.playerOpen(url, start, JSON.stringify(opts ?? {})),
    play: () => b.playerPlay(),
    pause: () => b.playerPause(),
    seek: (s) => b.playerSeek(s),
    stop: () => b.playerStop(),
    selectAudio: (n) => b.playerAudio(n),
    selectText: (n) => b.playerText(n),
    setFill: (f) => b.playerFill(f),
    state: () => b.playerState(),
  };
  const update: ShellUpdater = {
    // The check runs natively; its answer arrives as a window 'lc:update' event.
    check: () =>
      new Promise<UpdateState>((resolve) => {
        const done = (e: Event) => {
          const d = (e as CustomEvent).detail as UpdateState;
          if (d.checking) return;
          window.removeEventListener('lc:update', done);
          resolve(d);
        };
        window.addEventListener('lc:update', done);
        b.updateCheck();
      }),
    install: () => b.updateInstall(),
    channel: (test?: boolean) => b.updateChannel(test == null ? '' : String(test)),
  };
  const shell: LightconeShell = {
    platform: 'androidtv',
    version: b.version(),
    exit: () => b.exit(),
    caps: () => b.caps(),
    settings: () => b.settings(),
    player,
    update,
  };
  window.LightconeShell = shell;
}

/** The shell's last known update state (Android only), without a new check. */
export function androidUpdateState(): UpdateState | null {
  try {
    return b ? (JSON.parse(b.updateState()) as UpdateState) : null;
  } catch {
    return null;
  }
}
