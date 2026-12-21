import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import { elapsedSince } from '../../../platform/format';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

const tone: Record<string, string> = {
  NEW: 'bg-warning-soft text-warning-fg', ASSIGNED: 'bg-surface-2 text-ink', IN_PROGRESS: 'bg-primary-soft text-primary', WAITING_CUSTOMER: 'bg-surface-2 text-ink-muted',
  RESOLVED: 'bg-success-soft text-success-fg', CLOSED: 'bg-surface-2 text-ink-muted', CANCELLED: 'bg-surface-2 text-ink-muted',
};

export function CsStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`cs.status.${status}`, { defaultValue: status })}</span>;
}

/**
 * A missed SLA, calm like the leads list: a small dot and the label, plus how long ago when the deadline is given ("quá hạn · 3 giờ") –
 * amber in the first day, red after – so a queue of open tickets does not read as a wall of red badges.
 */
export function Overdue({ show, label, since }: { show: boolean; label: string; since?: string | null }) {
  if (!show) return null;
  const late = elapsedSince(since);
  const red = !late || late.hours >= 24;
  return (
    <span className={cx('inline-flex items-center gap-1.5 whitespace-nowrap text-xs font-medium', red ? 'text-danger-fg' : 'text-warning-fg')}>
      <span aria-hidden className={cx('h-1.5 w-1.5 shrink-0 rounded-full', red ? 'bg-danger' : 'bg-warning')} />
      {late ? `${label} · ${late.text}` : label}
    </span>
  );
}
