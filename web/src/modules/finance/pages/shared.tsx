import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', SUBMITTED: 'bg-warning-soft text-warning-fg',
  APPROVED: 'bg-primary-soft text-primary', PAID: 'bg-success-soft text-success-fg', ACCEPTED: 'bg-success-soft text-success-fg',
  CANCELLED: 'bg-surface-2 text-ink-muted', REJECTED: 'bg-danger-soft text-danger-fg', REVERSED: 'bg-danger-soft text-danger-fg',
  MATCHED: 'bg-success-soft text-success-fg', WITHIN_TOLERANCE: 'bg-success-soft text-success-fg', MISMATCH: 'bg-danger-soft text-danger-fg',
  NO_PO: 'bg-surface-2 text-ink-muted', SUGGESTED: 'bg-warning-soft text-warning-fg', UNMATCHED: 'bg-surface-2 text-ink-muted', IGNORED: 'bg-surface-2 text-ink-muted',
  ACTIVE: 'bg-success-soft text-success-fg', INACTIVE: 'bg-surface-2 text-ink-muted', OVER: 'bg-danger-soft text-danger-fg', NO_BUDGET: 'bg-warning-soft text-warning-fg',
  WITHIN: 'bg-success-soft text-success-fg',
};

/** A status / match / budget badge: the label comes from fin.value.* (falls back to the code). */
export function FinBadge({ value, t }: { value: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[value] ?? 'bg-surface-2')}>{t(`fin.value.${value}`, { defaultValue: value })}</span>;
}
