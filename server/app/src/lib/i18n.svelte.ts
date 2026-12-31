// The interface in another language. The pages are written in English; when Swedish is on, texts, labels
// and tooltips are swapped as they appear on the page, from the table in sv.ts. Anything marked
// translate="no" (titles, names, summaries, notes) is left alone, and so are attributes on data-raw.

type Lang = 'en' | 'sv';
let current = $state<Lang>('en');
let chosen = $state<string>('auto');
let table = new Map<string, string>();
let patterns: { re: RegExp; to: string }[] = [];
let observer: MutationObserver | null = null;

/** What the page wrote, and what we put there instead. */
const texts = new WeakMap<Text, { from: string; to: string }>();
const attrs = new WeakMap<Element, Record<string, { from: string; to: string }>>();
const ATTRS = ['aria-label', 'title', 'placeholder', 'alt'];

/** For dates and times: the chosen language, or the device's own when it's on automatic. */
export const locale = () => (chosen === 'sv' ? 'sv-SE' : undefined);

/** A time of day. An iPhone set to English says "5 PM" to web pages even when its own clock runs on
 *  24 hours, so in Europe, where that is how clocks run, the device's language doesn't decide it. */
export function clock(d: Date): string {
  const by24 = /^Europe\//.test(Intl.DateTimeFormat().resolvedOptions().timeZone ?? '');
  return d.toLocaleTimeString(locale(), by24 ? { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' } : { hour: 'numeric', minute: '2-digit' });
}

export function t(s: string): string {
  if (current === 'en') return s;
  const key = s.replace(/\s+/g, ' ').trim();
  if (!key) return s;
  let out = table.get(key);
  if (out === undefined) {
    for (const p of patterns) {
      const m = p.re.exec(key);
      if (m) {
        out = p.to.replace(/\{(t?)(\d)\}/g, (_, tr, i) => (tr ? t(m[+i + 1]) : m[+i + 1]));
        break;
      }
    }
  }
  if (out === undefined) return s;
  return /^\s*/.exec(s)![0] + out + /\s*$/.exec(s)![0];
}

const named = (el: Element) => !!el.closest('[translate="no"], script, style');
const own = (el: Element | null) => !el || named(el) || !!el.closest('textarea');

function text(n: Text) {
  const seen = texts.get(n);
  if (seen && n.data === seen.to) return;
  if (own(n.parentElement)) return;
  const to = t(n.data);
  if (to === n.data) return;
  texts.set(n, { from: n.data, to });
  n.data = to;
}

function attr(el: Element, name: string) {
  const v = el.getAttribute(name);
  if (!v || el.hasAttribute('data-raw') || named(el)) return;
  const seen = attrs.get(el)?.[name];
  if (seen && v === seen.to) return;
  const to = t(v);
  if (to === v) return;
  attrs.set(el, { ...attrs.get(el), [name]: { from: v, to } });
  el.setAttribute(name, to);
}

function walk(root: Node, each: (n: Node) => void) {
  const w = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
  for (let n: Node | null = root; n; n = w.nextNode()) each(n);
}

function translate(n: Node) {
  if (n instanceof Text) text(n);
  else if (n instanceof Element) for (const a of ATTRS) if (n.hasAttribute(a)) attr(n, a);
}

function restore(n: Node) {
  if (n instanceof Text) {
    const s = texts.get(n);
    if (s && n.data === s.to) n.data = s.from;
    texts.delete(n);
  } else if (n instanceof Element) {
    const s = attrs.get(n);
    for (const a in s) if (n.getAttribute(a) === s[a].to) n.setAttribute(a, s[a].from);
    attrs.delete(n);
  }
}

const plainConfirm = window.confirm.bind(window);

export async function setLanguage(setting: string | null | undefined) {
  chosen = setting || 'auto';
  const want: Lang = chosen === 'auto' ? (navigator.language?.toLowerCase().startsWith('sv') ? 'sv' : 'en') : chosen === 'sv' ? 'sv' : 'en';
  if (want === current) return;
  if (want === 'sv' && !table.size) {
    const sv = await import('./sv');
    table = new Map(Object.entries(sv.table));
    // The most specific pattern first: the one with the most fixed text.
    patterns = Object.entries(sv.patterns)
      .sort((a, b) => b[0].length - a[0].length)
      .map(([k, to]) => ({ re: new RegExp('^' + k.replace(/[.*+?^$()|[\]\\]/g, '\\$&').replace(/\{\d\}/g, '(.+?)') + '$'), to }));
  }
  current = want;
  document.documentElement.lang = want;
  observer?.disconnect();
  observer = null;
  if (want === 'en') {
    walk(document.body, restore);
    window.confirm = plainConfirm;
    return;
  }
  walk(document.body, translate);
  window.confirm = (m?: string) => plainConfirm(t(m ?? ''));
  observer = new MutationObserver((list) => {
    for (const m of list) {
      if (m.type === 'characterData') text(m.target as Text);
      else if (m.type === 'attributes') attr(m.target as Element, m.attributeName!);
      else for (const n of m.addedNodes) walk(n, translate);
    }
  });
  observer.observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ATTRS });
}
