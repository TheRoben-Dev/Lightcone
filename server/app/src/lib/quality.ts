// The streaming qualities, and what is left of them for someone an admin set a limit for.
export type QualityOption = { value: string; label: string };
export const qualities: QualityOption[] = [
  { value: 'original', label: 'Original' }, { value: '20000', label: '20 Mbps · 1080p' }, { value: '12000', label: '12 Mbps · 1080p' }, { value: '8000', label: '8 Mbps · 1080p' },
  { value: '4000', label: '4 Mbps · 720p' }, { value: '2000', label: '2 Mbps · 720p' }, { value: '1000', label: '1 Mbps · 480p' },
];
const over = (q: string, most?: string | null) => !!most && (q === 'original' || Number(q) > Number(most));
/** What someone may pick. `now` stays in the list: a file smaller than the limit plays as it is. */
export const upTo = (options: QualityOption[], most?: string | null, now?: string) => options.filter((o) => o.value === now || !over(o.value, most));
/** What their own pick comes down to. */
export const capped = (q: string, most?: string | null) => (over(q, most) ? most! : q);
