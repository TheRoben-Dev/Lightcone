// Messages between you and people you follow who follow you back: the list, and the number on its entry.
import { del, post } from './api';
import { fresh } from './cache';
import { app } from './store.svelte';
import type { By } from './social.svelte';

export interface ChatTitle { name: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null; url: string }
export interface Message { id: string; mine: boolean; text?: string | null; at: string; title?: ChatTitle | null; /** An invitation; `open`: it can still be joined. */ party?: { id: string; open: boolean } | null }
export interface ChatLine { with: By; unread: number; mine: boolean; text?: string | null; title?: string | null; at: string }
/** The latest messages with someone, oldest first. `may`: you follow each other, so you can write. */
export interface Chat { with: By; may: boolean; more: boolean; messages: Message[] }
/** What's written or picked but not sent yet. */
export interface Draft { text: string; item?: { id: string; title: string; poster?: string | null } | null }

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

  async refresh() {
    try {
      const got = await fresh<NonNullable<Messages['got']>>('/api/messages');
      if (got) this.got = got.data;
    } catch {
      /* the number can wait */
    }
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
