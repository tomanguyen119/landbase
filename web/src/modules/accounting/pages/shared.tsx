import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';
import { formatNumber } from '../../../platform/format';

export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);
/** Debit / credit cell of a book: zero stays blank (accounting convention), otherwise "1.250.000". */
export const money = (v: number) => (v === 0 ? '' : formatNumber(v));

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', SUBMITTED: 'warning', POSTED: 'success', CANCELLED: 'neutral', OPEN: 'success', LOCKED: 'neutral', ACTIVE: 'success', INACTIVE: 'neutral',
};
export function GlStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} size="sm">{t(`gl.status.${status}`, { defaultValue: status })}</Badge>;
}
