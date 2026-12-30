// What a sitting at the player keeps from one episode to the next: the volume, the sleep timer and
// how many episodes have run on by themselves. The player component is rebuilt for every title, so
// none of it can live there.

function stored(key: string, fallback: number) {
  try {
    const v = Number(localStorage.getItem(key) ?? fallback);
    return Number.isFinite(v) ? v : fallback;
  } catch {
    return fallback;
  }
}
function store(key: string, v: number) {
  try { localStorage.setItem(key, String(v)); } catch { /* private mode */ }
}

/** The volume fades over this long before the sleep timer pauses. */
const FADE = 30;

class PlayerSession {
  volume = $state(Math.min(1, Math.max(0, stored('lc.volume', 1))));
  muted = $state(stored('lc.muted', 0) === 1);
  /** What the sleep timer was set to: minutes, -1 = end of this title, 0 = off. */
  sleepChoice = $state(0);
  /** Seconds of playback left before it pauses (null = no countdown). */
  sleepLeft = $state<number | null>(null);
  /** Episodes in a row that started without anyone touching anything. */
  run = 0;
  /** The next title was started by the player itself (no recap or pre-show then). */
  continued = false;

  setVolume(v: number) {
    this.volume = Math.round(Math.min(1, Math.max(0, v)) * 100) / 100;
    if (this.volume > 0) this.setMuted(false);
    store('lc.volume', this.volume);
  }
  setMuted(on: boolean) {
    this.muted = on;
    store('lc.muted', on ? 1 : 0);
  }
  /** The volume to play at, with the sleep fade in. */
  get level() {
    const fade = this.sleepLeft != null && this.sleepLeft < FADE ? Math.max(0, this.sleepLeft / FADE) : 1;
    return this.volume * fade;
  }

  setSleep(minutes: number) {
    this.sleepChoice = minutes;
    this.sleepLeft = minutes > 0 ? minutes * 60 : null;
  }
  get sleepAtEnd() {
    return this.sleepChoice < 0;
  }
  /** Called once a second while playing; true when it's time to pause. */
  tick(): boolean {
    if (this.sleepLeft == null) return false;
    this.sleepLeft -= 1;
    if (this.sleepLeft > 0) return false;
    this.setSleep(0);
    return true;
  }

  /** The player was closed (not just moving on to the next title). */
  end() {
    this.setSleep(0);
    this.run = 0;
    this.continued = false;
  }
}

export const session = new PlayerSession();

/** Volume can be set from the page (iPhone and iPad only follow the hardware buttons). */
export const canSetVolume = (() => {
  try {
    const v = document.createElement('video');
    v.volume = 0.5;
    return v.volume === 0.5;
  } catch {
    return false;
  }
})();

type FsElement = HTMLElement & { webkitRequestFullscreen?: () => void };
type FsDocument = Document & { webkitFullscreenEnabled?: boolean; webkitFullscreenElement?: Element | null; webkitExitFullscreen?: () => void };

export const fullscreen = {
  /** False on iPhone, which only has the system player's full screen; there the app already fills the display. */
  get ok() {
    return !!(document.fullscreenEnabled || (document as FsDocument).webkitFullscreenEnabled);
  },
  get on() {
    return !!(document.fullscreenElement || (document as FsDocument).webkitFullscreenElement);
  },
  // The whole page goes full screen, not just the video, so Lightcone's controls and sheets come along.
  enter() {
    const el = document.documentElement as FsElement;
    if (el.requestFullscreen) void el.requestFullscreen({ navigationUI: 'hide' }).catch(() => {});
    else el.webkitRequestFullscreen?.();
  },
  exit() {
    if (document.fullscreenElement) void document.exitFullscreen().catch(() => {});
    else if (this.on) (document as FsDocument).webkitExitFullscreen?.();
  },
};
