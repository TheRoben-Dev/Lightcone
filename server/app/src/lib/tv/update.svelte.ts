// The TV shell's own updates (the Android TV app updates itself from GitHub releases). The shell
// checks at launch and reports through window 'lc:update'; the card and Settings > TV app read it here.
import { tv } from './shell.svelte';

export type ShellUpdate = { current: string; latest?: string | null; available: boolean; notes?: string | null; test: boolean; checking?: boolean; error?: string | null; installing?: boolean };

class ShellUpdates {
  state = $state<ShellUpdate | null>(null);
  dismissed = $state(false);

  init() {
    window.addEventListener('lc:update', (e) => {
      this.state = (e as CustomEvent).detail as ShellUpdate;
    });
  }

  get supported() {
    return !!tv.shell?.update;
  }

  async check() {
    const u = tv.shell?.update;
    if (!u) return;
    this.state = { ...(this.state ?? { current: tv.shell?.version ?? '', available: false, test: false }), checking: true, error: null };
    const r = await u.check();
    this.state = typeof r === 'string' ? JSON.parse(r) : r;
  }

  install() {
    tv.shell?.update?.install();
  }

  setTest(on: boolean) {
    tv.shell?.update?.channel?.(on);
    void this.check();
  }
}

export const shellUpdates = new ShellUpdates();
