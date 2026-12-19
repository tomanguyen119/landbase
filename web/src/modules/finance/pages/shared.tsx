import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', SUBMITTED: 'bg-warning-soft text-warning',
  APPROVED: 'bg-primary-soft text-primary', PAID: 'bg-success-soft text-success', ACCEPTED: 'bg-success-soft text-success',
  CANCELLED: 'bg-surface-2 text-ink-muted', REJECTED: 'bg-danger-soft text-danger', REVERSED: 'bg-danger-soft text-danger',
  MATCHED: 'bg-success-soft text-success', WITHIN_TOLERANCE: 'bg-success-soft text-success', MISMATCH: 'bg-danger-soft text-danger',
  NO_PO: 'bg-surface-2 text-ink-muted', SUGGESTED: 'bg-warning-soft text-warning', UNMATCHED: 'bg-surface-2 text-ink-muted', IGNORED: 'bg-surface-2 text-ink-muted',
  ACTIVE: 'bg-success-soft text-success', INACTIVE: 'bg-surface-2 text-ink-muted', OVER: 'bg-danger-soft text-danger', NO_BUDGET: 'bg-warning-soft text-warning',
  WITHIN: 'bg-success-soft text-success',
};

/** A status / match / budget badge: the label comes from fin.value.* (falls back to the code). */
export function FinBadge({ value, t }: { value: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[value] ?? 'bg-surface-2')}>{t(`fin.value.${value}`, { defaultValue: value })}</span>;
}
