/** BQ-185 (ADR-090): placeholders of the business's due-term phrases, filled in by the server. */
export const DUE_TERM_PLACEHOLDERS = ['{days}', '{date}', '{milestone}'] as const;

/** Placeholders a phrase uses that the server does not know (shown as a warning; the server prints them as typed). */
export function unknownPlaceholders(template: string): string[] {
  return [...new Set(template.match(/\{[^}]*\}/g) ?? [])].filter((p) => !(DUE_TERM_PLACEHOLDERS as readonly string[]).includes(p));
}
