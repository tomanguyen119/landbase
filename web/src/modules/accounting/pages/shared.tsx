import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);
export const money = (v: number) => (v === 0 ? '' : v.toLocaleString('vi-VN'));

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', SUBMITTED: 'bg-warning-soft text-warning', POSTED: 'bg-success-soft text-success', CANCELLED: 'bg-surface-2 text-ink-muted',
  OPEN: 'bg-success-soft text-success', LOCKED: 'bg-surface-2 text-ink-muted', ACTIVE: 'bg-success-soft text-success', INACTIVE: 'bg-surface-2 text-ink-muted',
};
export function GlStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`gl.status.${status}`, { defaultValue: status })}</span>;
}
