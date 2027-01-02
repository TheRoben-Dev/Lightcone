// A line to the server over which it tells this window things the moment they happen (server-sent events,
// /api/live). It is up while the site is in view, and a phone that slept or changed networks gets a new one.
// Anything that may have been missed in between is for the listeners to look up: see keepLooking.

import { post } from './api';

const names = new Map<string, Set<(data: never) => void>>();
const ups = new Set<() => void>();
let line: EventSource | null = null;
let isUp = false;
let heard = 0;
/** When this window last said it is there, which is what makes someone online. */
let said = 0;

function hangUp() {
  line?.close();
  line = null;
  isUp = false;
}
function hear(to: EventSource, name: string) {
  to.addEventListener(name, (e) => {
    heard = Date.now();
    const data = JSON.parse((e as MessageEvent).data);
    for (const f of [...(names.get(name) ?? [])]) f(data as never);
  });
}
function call() {
  hangUp();
  const now = (line = new EventSource('/api/live'));
  heard = Date.now();
  now.addEventListener('beat', () => {
    heard = Date.now();
    if (isUp) return;
    isUp = true;
    said = Date.now();
    for (const f of [...ups]) f();
  });
  for (const name of names.keys()) hear(now, name);
  now.onerror = () => {
    if (line !== now) return;
    isUp = false;
    // The browser tries again by itself, except when the server said no.
    if (now.readyState === EventSource.CLOSED) line = null;
  };
}

export const live = {
  /** Calls `f` with every piece of news by this name. Stops with what it returns. */
  on<T>(name: string, f: (data: T) => void) {
    let all = names.get(name);
    if (!all) {
      names.set(name, (all = new Set()));
      if (line) hear(line, name);
    }
    all.add(f);
    return () => void all.delete(f);
  },
  /** Calls `f` each time the line comes up, also after a drop: news may have been missed. */
  onUp(f: () => void) {
    ups.add(f);
    return () => void ups.delete(f);
  },
  /** Keeps the line up, for someone who is signed in. Stops with what it returns. */
  connect() {
    let away = 0;
    const seen = () => {
      clearTimeout(away);
      if (document.hidden) away = window.setTimeout(hangUp, 30_000);
      // The server is heard every 15 seconds.
      else if (!line || Date.now() - heard > 17_000) call();
    };
    const back = () => { if (!document.hidden) call(); };
    seen();
    const here = setInterval(() => {
      if (document.hidden || !isUp || Date.now() - said < 25_000) return;
      said = Date.now();
      post('/api/live/here').catch(() => {});
    }, 5000);
    const timer = setInterval(() => { if (!document.hidden && (!line || Date.now() - heard > (isUp ? 35_000 : 9_000))) call(); }, 5000);
    document.addEventListener('visibilitychange', seen);
    window.addEventListener('online', back);
    return () => {
      clearInterval(timer);
      clearInterval(here);
      clearTimeout(away);
      document.removeEventListener('visibilitychange', seen);
      window.removeEventListener('online', back);
      hangUp();
    };
  },
  /**
   * For what the line carries: looks now, when the page comes into view and when the line comes up. While it is
   * down it looks every `every` ms instead, and otherwise once a minute to be sure. Stops with what it returns.
   */
  keepLooking(look: () => void, every: number) {
    let last = 0;
    const go = () => { if (!document.hidden) { last = Date.now(); look(); } };
    go();
    const timer = setInterval(() => { if (!isUp || Date.now() - last > 60_000) go(); }, every);
    const off = this.onUp(go);
    document.addEventListener('visibilitychange', go);
    return () => { clearInterval(timer); off(); document.removeEventListener('visibilitychange', go); };
  },
};
