// Messages between you and people you follow who follow you back, and in groups of them: the list, and the number on its entry.
import { del, post } from './api';
import { fresh } from './cache';
import { live } from './live';
import type { Gif } from './gifs.svelte';
import type { Guessed } from './guesses';
import type { Throw } from './houseKinds';
import { app } from './store.svelte';
import type { By, SceneCard } from './social.svelte';

export interface ChatTitle { name: string; kind: 'movie' | 'show'; year?: number | null; poster?: string | null; url: string }
/** A person, or a group: that has an id and a name too, and everything about it in `group`. `named`: they gave it a name; otherwise it goes by who is in it. */
export type With = By & { group?: { named: boolean; owner: string; muted: boolean; people: By[] } };
/** In a group, something that happened. `name`: what it's called now. */
export interface Happened { kind: 'made' | 'added' | 'left' | 'removed' | 'named'; who: By; name?: string | null; people: By[] }
/** As many as a watch party holds. */
export const MOST = 12;
/** `who`: names. */
export interface Mark { kind: Throw; mine: boolean; count: number; who?: string[] }
export interface Message { id: string; mine: boolean; /** Who wrote it, in a group. */ from?: By | null; event?: Happened | null; text?: string | null; gif?: Gif | null; marks?: Mark[]; at: string; title?: ChatTitle | null; /** An invitation; `open`: it can still be joined. */ party?: { id: string; open: boolean } | null; /** An invitation to swipe for a title. */ swipe?: { id: string; open: boolean } | null; scene?: SceneCard | null; /** What the sender thinks the other will give the title. */ guess?: Guessed | null }
export interface ChatLine { with: With; unread: number; mine: boolean; /** In a group, the first name of who wrote it. */ from?: string | null; event?: Happened | null; text?: string | null; gif?: boolean; swipe?: boolean; title?: string | null; at: string }
/** The latest messages with someone, oldest first. `may`: you follow each other, so you can write. */
export interface Chat { with: With; may: boolean; more: boolean; messages: Message[] }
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

const group = (id: string) => `/api/groups/${encodeURIComponent(id)}`;
export const groupsApi = {
  make: (people: string[], name: string) => post<With>('/api/groups', { people, name }),
  rename: (id: string, name: string) => post<With>(group(id), { name }),
  mute: (id: string, muted: boolean) => post<With>(group(id), { muted }),
  add: (id: string, people: string[]) => post<With>(`${group(id)}/people`, { people }),
  /** Someone else, or yourself to leave. */
  out: (id: string, who: string) => del<With>(`${group(id)}/people/${encodeURIComponent(who)}`),
};
/** What happened, in words. */
export function told(e: Happened, me?: string): string {
  const name = (p: By) => (p.id === me ? 'you' : p.name), who = e.who.id === me ? 'You' : e.who.name;
  const people = e.people.map(name), list = people.length > 1 ? `${people.slice(0, -1).join(', ')} and ${people.at(-1)}` : (people[0] ?? 'someone');
  switch (e.kind) {
    case 'made': return `${who} made the group`;
    case 'added': return `${who} added ${list}`;
    case 'removed': return `${who} removed ${list}`;
    case 'left': return `${who} left`;
    case 'named': return e.name ? `${who} named the group ${e.name}` : `${who} took the group’s name away`;
  }
}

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
