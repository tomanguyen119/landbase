import type { TFunction } from 'i18next';
import { Badge, controlCls, type Tone } from '../../../design-system';

/** Raw controls without a design-system wrapper (multi-selects, file inputs' neighbours) use the design-system control look. */
export const inputCls = controlCls;

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', ACTIVE: 'success', SUSPENDED: 'warning', EXPIRED: 'neutral', TERMINATED: 'danger',
  CANCELLED: 'neutral', REVOKED: 'neutral',
};

export function AgyStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`agy.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Warning note (status text on a soft background uses the -fg token). */
export const warnCls = 'rounded-md border border-warning/25 bg-warning-soft px-3 py-2 text-sm text-warning-fg';
