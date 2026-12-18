import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', APPROVED: 'bg-info-soft text-info',
  IN_PROGRESS: 'bg-info-soft text-info', COMPLETED: 'bg-success-soft text-success', CANCELLED: 'bg-surface-2 text-ink-muted',
  PENDING_ELIGIBILITY: 'bg-warning-soft text-warning', NOT_ELIGIBLE: 'bg-danger-soft text-danger', ELIGIBLE: 'bg-info-soft text-info',
  AWAITING_REGISTRATION: 'bg-info-soft text-info', SCHEDULED: 'bg-info-soft text-info', NOTIFIED: 'bg-info-soft text-info',
  INSPECTING: 'bg-info-soft text-info', MINUTES_DRAFTING: 'bg-warning-soft text-warning', HANDED_OVER: 'bg-success-soft text-success',
  REFUSED: 'bg-danger-soft text-danger', POSTPONED: 'bg-surface-2 text-ink-muted', APPOINTMENT_CANCELLED: 'bg-surface-2 text-ink-muted',
  PASS: 'bg-success-soft text-success', FAIL: 'bg-danger-soft text-danger', INCOMPLETE: 'bg-warning-soft text-warning',
  NOT_CHECKED: 'bg-warning-soft text-warning', NOT_APPLICABLE: 'bg-surface-2 text-ink-muted', CONFIRMED: 'bg-success-soft text-success',
  HANDED_OVER_WITH_DEFECTS: 'bg-warning-soft text-warning', NEW: 'bg-warning-soft text-warning', ASSIGNED: 'bg-info-soft text-info',
  AWAITING_VERIFICATION: 'bg-warning-soft text-warning', DONE: 'bg-info-soft text-info', FAILED_VERIFICATION: 'bg-danger-soft text-danger',
  ON_HOLD: 'bg-surface-2 text-ink-muted', CLOSED: 'bg-success-soft text-success', PASS_WITH_DEFECTS: 'bg-warning-soft text-warning',
  SUPERSEDED: 'bg-surface-2 text-ink-muted', SIGNED: 'bg-success-soft text-success', VOIDED: 'bg-surface-2 text-ink-muted',
};

export function HdoStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`hdo.status.${status}`, { defaultValue: status })}</span>;
}
