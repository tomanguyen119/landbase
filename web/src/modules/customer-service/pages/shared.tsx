import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

const tone: Record<string, string> = {
  NEW: 'bg-warning-soft text-warning', ASSIGNED: 'bg-surface-2 text-ink', IN_PROGRESS: 'bg-primary-soft text-primary', WAITING_CUSTOMER: 'bg-surface-2 text-ink-muted',
  RESOLVED: 'bg-success-soft text-success', CLOSED: 'bg-surface-2 text-ink-muted', CANCELLED: 'bg-surface-2 text-ink-muted',
};

export function CsStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`cs.status.${status}`, { defaultValue: status })}</span>;
}

export function Overdue({ show, label }: { show: boolean; label: string }) {
  return show ? <span className="ml-1 rounded bg-danger-soft px-1.5 py-0.5 text-xs font-medium text-danger">{label}</span> : null;
}
