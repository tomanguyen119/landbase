import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'info',
  IN_PROGRESS: 'info', COMPLETED: 'success', CANCELLED: 'neutral',
  PENDING_ELIGIBILITY: 'warning', NOT_ELIGIBLE: 'danger', ELIGIBLE: 'info',
  AWAITING_REGISTRATION: 'info', SCHEDULED: 'info', NOTIFIED: 'info',
  INSPECTING: 'info', MINUTES_DRAFTING: 'warning', HANDED_OVER: 'success',
  REFUSED: 'danger', POSTPONED: 'neutral', APPOINTMENT_CANCELLED: 'neutral',
  PASS: 'success', FAIL: 'danger', INCOMPLETE: 'warning',
  NOT_CHECKED: 'warning', NOT_APPLICABLE: 'neutral', CONFIRMED: 'success',
  HANDED_OVER_WITH_DEFECTS: 'warning', NEW: 'warning', ASSIGNED: 'info',
  AWAITING_VERIFICATION: 'warning', DONE: 'info', FAILED_VERIFICATION: 'danger',
  ON_HOLD: 'neutral', CLOSED: 'success', PASS_WITH_DEFECTS: 'warning',
  SUPERSEDED: 'neutral', SIGNED: 'success', VOIDED: 'neutral',
};

/** Status of a plan, unit, check, inspection, defect or minutes – Badge tones (text on *-soft uses the *-fg tokens). */
export function HdoStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`hdo.status.${status}`, { defaultValue: status })}</Badge>;
}
