// Messages between you and people you follow who follow you back: the list, and the number on its entry.
import { del, post } from './api';
import { fresh } from './cache';
import { live } from './live';
import type { Gif } from './gifs.svelte';
import type { Guessed } from './guesses';
import type { Throw } from './houseKinds';
import { app } from './store.svelte';
import type { By, SceneCard } from './social.svelte';

export interface ChatTitle { name: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null; url: string }
export interface Mark { kind: Throw; mine: boolean; count: number }
export interface Message { id: string; mine: boolean; text?: string | null; gif?: Gif | null; marks?: Mark[]; at: string; title?: ChatTitle | null; /** An invitation; `open`: it can still be joined. */ party?: { id: string; open: boolean } | null; /** An invitation to swipe for a title. */ swipe?: { id: string; open: boolean } | null; scene?: SceneCard | null; /** What the sender thinks the other will give the title. */ guess?: Guessed | null }
export interface ChatLine { with: By; unread: number; mine: boolean; text?: string | null; gif?: boolean; swipe?: boolean; title?: string | null; at: string }
/** The latest messages with someone, oldest first. `may`: you follow each other, so you can write. */
export interface Chat { with: By; may: boolean; more: boolean; messages: Message[] }
/** What's written or picked but not sent yet. */
export interface Draft { text: string; item?: { id: string; title: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null } | null; guess?: number }

/** `message`: what was written. Without one, something else about the chat changed: read, or deleted. */
export interface News { with: string; message: Message | null }
/** A reaction came or went. `seed`: it was put there just now, and this is what its chances are drawn from. */
export interface Marked { with: string; message: string; marks: Mark[]; kind: Throw; seed: number | null; mine: boolean }

const at = (id: string) => `/api/messages/${encodeURIComponent(id)}`;
export const messagesApi = {
  path: at,
  before: (id: string, message: string) => `${at(id)}?before=${encodeURIComponent(message)}`,
  send: (id: string, b: { text: string; itemId?: string; guess?: number; gif?: Gif; /** The same one tried again is still one message. */ key: string }) => post<Message>(at(id), b, 15_000),
  see: (id: string, until: string) => post(`${at(id)}/seen`, { until }),
  mark: (id: string, message: string, b: { kind: Throw; on: boolean; seed: number }) => post<{ marks: Mark[] }>(`${at(id)}/${encodeURIComponent(message)}/mark`, b, 15_000),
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
        const got = await fresh<NonNullable<Messages['got']>>('/api/messages', 10_000);
        if (got && !this.again) this.got = got.data;
      } while (this.again);
    } catch {
      /* the number can wait */
    } finally {
      this.asking = false;
    }
  }

  constructor() {
    live.on<News>('chat', (n) => {
      // What arrives in the open chat is read at once, and the number is looked up after that.
      if (!(n.message && !n.message.mine && n.with === app.chat && !document.hidden)) void this.refresh();
    });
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
