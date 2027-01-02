// Messages between you and people you follow who follow you back: the list, and the number on its entry.
import { del, post } from './api';
import { fresh } from './cache';
import { app } from './store.svelte';
import type { By } from './social.svelte';

export interface ChatTitle { name: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null; url: string }
export interface Message { id: string; mine: boolean; text?: string | null; at: string; title?: ChatTitle | null }
export interface ChatLine { with: By; unread: number; mine: boolean; text?: string | null; title?: string | null; at: string }
/** The latest messages with someone, oldest first. `may`: you follow each other, so you can write. */
export interface Chat { with: By; may: boolean; more: boolean; messages: Message[] }
/** What's written or picked but not sent yet. */
export interface Draft { text: string; item?: { id: string; title: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null } | null }

/** `message`: what was written. Without one, something else about the chat changed: read, or deleted. */
export interface News { with: string | null; message: Message | null }

const at = (id: string) => `/api/messages/${encodeURIComponent(id)}`;
export const messagesApi = {
  path: at,
  before: (id: string, message: string) => `${at(id)}?before=${encodeURIComponent(message)}`,
  send: (id: string, b: { text: string; itemId?: string }) => post<Message>(at(id), b),
  see: (id: string, until: string) => post(`${at(id)}/seen`, { until }),
  remove: (id: string, message: string) => del(`${at(id)}/${encodeURIComponent(message)}`),
};

class Messages {
  got = $state.raw<{ unread: number; chats: ChatLine[] } | null>(null);
  readonly unread = $derived(this.got?.unread ?? 0);
  /** By person: a click beside the pop-up closes it, and must not lose half a message. */
  drafts: Record<string, Draft> = {};

  private asking = false;
  private again = false;
  async refresh() {
    // One at a time: an answer asked for before the latest news could miss it, so then it asks once more.
    if (this.asking) return void (this.again = true);
    this.asking = true;
    try {
      do {
        this.again = false;
        const got = await fresh<NonNullable<Messages['got']>>('/api/messages');
        if (got && !this.again) this.got = got.data;
      } while (this.again);
    } catch {
      /* the number can wait */
    } finally {
      this.asking = false;
    }
  }

  /** The server tells this window about messages as they happen. Without it, the site asks now and then. */
  private live = false;
  private line: EventSource | null = null;
  private heard = 0;
  private listeners = new Set<(n: News) => void>();
  /** Called with every piece of news, and with `with: null` when the line is (back) up and anything may have happened. */
  listen(f: (n: News) => void) {
    this.listeners.add(f);
    return () => void this.listeners.delete(f);
  }
  private tell(n: News) {
    for (const f of this.listeners) f(n);
    // What arrives in the open chat is read at once, and the number is looked up after that.
    if (!(n.message && !n.message.mine && n.with === app.chat && !document.hidden)) void this.refresh();
  }
  private hangUp() {
    this.line?.close();
    this.line = null;
    this.live = false;
  }
  private call() {
    this.hangUp();
    const line = (this.line = new EventSource('/api/live'));
    this.heard = Date.now();
    line.addEventListener('beat', () => {
      this.heard = Date.now();
      if (this.live) return;
      this.live = true;
      this.tell({ with: null, message: null });
    });
    line.addEventListener('chat', (e) => {
      this.heard = Date.now();
      this.tell(JSON.parse(e.data));
    });
    line.onerror = () => {
      this.live = false;
      // The browser tries again by itself, except when the server said no.
      if (line.readyState === EventSource.CLOSED && this.line === line) this.line = null;
    };
  }
  /** Keeps the line up while the site is in view; a phone that slept or changed networks gets a new one. */
  connect() {
    let away = 0;
    const check = () => {
      if (document.hidden) return;
      // The server is heard every 15 seconds.
      if (!this.line || Date.now() - this.heard > 35_000) this.call();
    };
    const seen = () => {
      clearTimeout(away);
      if (document.hidden) away = window.setTimeout(() => this.hangUp(), 30_000);
      else if (!this.line || Date.now() - this.heard > 17_000) this.call();
    };
    const back = () => { if (!document.hidden) this.call(); };
    seen();
    const timer = setInterval(check, 5000);
    document.addEventListener('visibilitychange', seen);
    window.addEventListener('online', back);
    return () => {
      clearInterval(timer);
      clearTimeout(away);
      document.removeEventListener('visibilitychange', seen);
      window.removeEventListener('online', back);
      this.hangUp();
    };
  }
  /** Looks every so often while the line is down, and only once in a while when it's up. Stops with what it returns. */
  keepLooking(look: () => void, every: number) {
    let last = Date.now();
    const go = () => { if (!document.hidden) { last = Date.now(); look(); } };
    go();
    const timer = setInterval(() => { if (!this.live || Date.now() - last > 60_000) go(); }, every);
    document.addEventListener('visibilitychange', go);
    return () => { clearInterval(timer); document.removeEventListener('visibilitychange', go); };
  }
  /** The list, or what you and someone wrote. */
  open(id = '') {
    app.notices = false;
    app.chat = id;
  }
  close() {
    app.chat = null;
  }
  /** Someone else signed in. */
  reset() {
    this.got = null;
    this.drafts = {};
    app.chat = null;
  }
}
export const messages = new Messages();
