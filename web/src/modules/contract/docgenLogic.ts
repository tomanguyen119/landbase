import type { DocumentFieldReference, MergeField } from './api';

/** The merge token a template author types in Word. */
export const fieldToken = (code: string) => `{{${code}}}`;
export const blockTokens = (block: string) => [`{{#${block}}}`, `{{/${block}}}`] as const;

export type FieldRow = { group: string; token: string; label: string; kind: MergeField['kind'] | 'Custom'; pii: boolean };

/**
 * Flat, searchable rows of a field reference: document fields (money fields also with their ".words" companion), block fields shown inside
 * their block, then the non-sensitive custom fields. The query matches the token or the label, accents ignored.
 */
export function fieldRows(ref: DocumentFieldReference, query = ''): FieldRow[] {
  const rows: FieldRow[] = [];
  const add = (group: string, f: MergeField, prefix = '') => {
    rows.push({ group, token: fieldToken(prefix + f.code), label: f.label, kind: f.kind, pii: f.pii });
    if (f.kind === 'Money') rows.push({ group, token: fieldToken(prefix + f.code + ref.wordsSuffix), label: `${f.label} (bằng chữ)`, kind: 'Text', pii: false });
  };
  for (const g of ref.groups) for (const f of g.fields) add(g.label, f);
  for (const b of ref.blocks) {
    const [open, close] = blockTokens(b.code);
    for (const f of b.fields) add(`${b.label} – ${open} … ${close}`, f);
  }
  for (const c of ref.customFields) rows.push({ group: 'Trường tùy chỉnh', token: fieldToken(c.code), label: c.label, kind: 'Custom', pii: false });
  const q = fold(query.trim());
  return q ? rows.filter((r) => fold(r.token).includes(q) || fold(r.label).includes(q)) : rows;
}

const fold = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase();

/** Which record id a preview / generation of the type takes (the screen it is generated from). */
export const RECORD_HINT_KEY: Record<string, string> = {
  SALE_CONTRACT: 'docgen.record.SALE_CONTRACT', DEPOSIT_AGREEMENT: 'docgen.record.DEPOSIT_AGREEMENT', PAYMENT_NOTICE: 'docgen.record.PAYMENT_NOTICE',
  HANDOVER_NOTICE: 'docgen.record.HANDOVER', HANDOVER_MINUTES: 'docgen.record.HANDOVER', LATE_PENALTY_NOTICE: 'docgen.record.LATE_PENALTY_NOTICE',
  PAYMENT_METHOD_AMENDMENT: 'docgen.record.PAYMENT_METHOD_AMENDMENT',
};

/** Client-side pre-check of the chosen file (the server checks again): .docx only, no macro-enabled formats, at most 5 MB. */
export function templateFileProblem(file: File | null): 'none' | 'macro' | 'notDocx' | 'tooLarge' | null {
  if (!file) return 'none';
  const name = file.name.toLowerCase();
  if (name.endsWith('.docm') || name.endsWith('.dotm')) return 'macro';
  if (!name.endsWith('.docx')) return 'notDocx';
  if (file.size > 5 * 1024 * 1024) return 'tooLarge';
  return null;
}
