import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', SUBMITTED: 'warning', APPROVED: 'primary', PAID: 'success', ACCEPTED: 'success', CANCELLED: 'neutral',
  REJECTED: 'danger', REVERSED: 'danger', MATCHED: 'success', WITHIN_TOLERANCE: 'success', MISMATCH: 'danger', NO_PO: 'neutral', SUGGESTED: 'warning',
  UNMATCHED: 'neutral', IGNORED: 'neutral', ACTIVE: 'success', INACTIVE: 'neutral', OVER: 'danger', NO_BUDGET: 'warning', WITHIN: 'success',
};

/** A status / match / budget badge (design-system Badge): the label comes from fin.value.* (falls back to the code). */
export function FinBadge({ value, t }: { value: string; t: TFunction }) {
  return <Badge tone={tone[value] ?? 'neutral'} size="sm">{t(`fin.value.${value}`, { defaultValue: value })}</Badge>;
}
