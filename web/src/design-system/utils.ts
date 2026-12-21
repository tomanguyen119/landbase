/** Joins class names, skipping falsy values. */
export const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

/** The focus ring every custom control uses (token `focus`, 2px, offset). */
export const focusRing = 'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus';

export const FOCUSABLE =
  'a[href], area[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), ' +
  '[tabindex]:not([tabindex="-1"]), [contenteditable="true"]';

export const focusables = (root: HTMLElement | null): HTMLElement[] =>
  root ? Array.from(root.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((el) => !el.hasAttribute('inert') && el.getAttribute('aria-hidden') !== 'true') : [];

/** Initials for an avatar: first letter of the family name and of the given name ("Nguyễn Văn An" → "NA"); one word → its first two letters. */
export function initials(name: string | null | undefined): string {
  // letters only: a bracketed suffix ("(mẫu)") and punctuation never become an initial (ui-polish 2026-12)
  const words = (name ?? '').replace(/\([^)]*\)?/g, ' ').split(/\s+/).map((x) => x.replace(/[^\p{L}\p{N}]/gu, '')).filter(Boolean);
  if (words.length === 0) return '?';
  const first = (w: string) => Array.from(w)[0] ?? '';
  if (words.length === 1) return Array.from(words[0]!).slice(0, 2).join('').toLocaleUpperCase('vi');
  return (first(words[0]!) + first(words[words.length - 1]!)).toLocaleUpperCase('vi');
}
