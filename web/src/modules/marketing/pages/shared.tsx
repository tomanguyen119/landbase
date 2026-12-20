import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', ACTIVE: 'success', PAUSED: 'warning', ENDED: 'neutral', CANCELLED: 'neutral', RECORDED: 'success', VOIDED: 'danger',
};

export function MktStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`mkt.status.${status}`, { defaultValue: status })}</Badge>;
}

/** A labelled figure (local; proposed for promotion as a "MetricTile"): full value in tabular figures, no rounding. */
export function MetricTile({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0 rounded-lg border border-line bg-surface p-3 shadow-card">
      <div className="truncate text-caption text-ink-muted">{label}</div>
      <div className="num mt-1 truncate text-headline text-ink" title={value}>{value}</div>
    </div>
  );
}
