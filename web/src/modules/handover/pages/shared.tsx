import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', APPROVED: 'bg-info-soft text-info-fg',
  IN_PROGRESS: 'bg-info-soft text-info-fg', COMPLETED: 'bg-success-soft text-success-fg', CANCELLED: 'bg-surface-2 text-ink-muted',
  PENDING_ELIGIBILITY: 'bg-warning-soft text-warning-fg', NOT_ELIGIBLE: 'bg-danger-soft text-danger-fg', ELIGIBLE: 'bg-info-soft text-info-fg',
  AWAITING_REGISTRATION: 'bg-info-soft text-info-fg', SCHEDULED: 'bg-info-soft text-info-fg', NOTIFIED: 'bg-info-soft text-info-fg',
  INSPECTING: 'bg-info-soft text-info-fg', MINUTES_DRAFTING: 'bg-warning-soft text-warning-fg', HANDED_OVER: 'bg-success-soft text-success-fg',
  REFUSED: 'bg-danger-soft text-danger-fg', POSTPONED: 'bg-surface-2 text-ink-muted', APPOINTMENT_CANCELLED: 'bg-surface-2 text-ink-muted',
  PASS: 'bg-success-soft text-success-fg', FAIL: 'bg-danger-soft text-danger-fg', INCOMPLETE: 'bg-warning-soft text-warning-fg',
  NOT_CHECKED: 'bg-warning-soft text-warning-fg', NOT_APPLICABLE: 'bg-surface-2 text-ink-muted', CONFIRMED: 'bg-success-soft text-success-fg',
  HANDED_OVER_WITH_DEFECTS: 'bg-warning-soft text-warning-fg', NEW: 'bg-warning-soft text-warning-fg', ASSIGNED: 'bg-info-soft text-info-fg',
  AWAITING_VERIFICATION: 'bg-warning-soft text-warning-fg', DONE: 'bg-info-soft text-info-fg', FAILED_VERIFICATION: 'bg-danger-soft text-danger-fg',
  ON_HOLD: 'bg-surface-2 text-ink-muted', CLOSED: 'bg-success-soft text-success-fg', PASS_WITH_DEFECTS: 'bg-warning-soft text-warning-fg',
  SUPERSEDED: 'bg-surface-2 text-ink-muted', SIGNED: 'bg-success-soft text-success-fg', VOIDED: 'bg-surface-2 text-ink-muted',
};

export function HdoStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`hdo.status.${status}`, { defaultValue: status })}</span>;
}
