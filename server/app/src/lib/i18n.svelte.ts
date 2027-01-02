// How dates, times and numbers are written. The site is in English only.

/** The device's own kind of English. On a device set to another language it's British English, so a
 *  Swedish phone doesn't put "lördag" in an English sentence. */
const english = (navigator.languages ?? [navigator.language]).find((l) => /^en\b/i.test(l)) ?? 'en-GB';

export const locale = () => english;

/** A time of day. An iPhone set to English says "5 PM" to web pages even when its own clock runs on
 *  24 hours, so in Europe, where that is how clocks run, the device's language doesn't decide it. */
export function clock(d: Date): string {
  const by24 = /^Europe\//.test(Intl.DateTimeFormat().resolvedOptions().timeZone ?? '');
  return d.toLocaleTimeString(locale(), by24 ? { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' } : { hour: 'numeric', minute: '2-digit' });
}
