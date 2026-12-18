import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', ACTIVE: 'bg-success-soft text-success', PAUSED: 'bg-warning-soft text-warning', ENDED: 'bg-surface-2 text-ink-muted',
  CANCELLED: 'bg-surface-2 text-ink-muted', RECORDED: 'bg-success-soft text-success', VOIDED: 'bg-danger-soft text-danger',
};

export function MktStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`mkt.status.${status}`, { defaultValue: status })}</span>;
}
