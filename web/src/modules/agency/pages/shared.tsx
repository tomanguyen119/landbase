import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', ACTIVE: 'bg-success-soft text-success-fg',
  SUSPENDED: 'bg-warning-soft text-warning-fg', EXPIRED: 'bg-surface-2 text-ink-muted', TERMINATED: 'bg-danger-soft text-danger-fg',
  CANCELLED: 'bg-surface-2 text-ink-muted', REVOKED: 'bg-surface-2 text-ink-muted',
};

export function AgyStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`agy.status.${status}`, { defaultValue: status })}</span>;
}
