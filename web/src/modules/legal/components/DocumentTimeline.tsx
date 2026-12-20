import { BadgeCheck, Ban, CalendarCheck, CalendarClock, CalendarX, FilePlus2, Replace, Stamp, type LucideIcon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import { formatDate, formatDateTime } from '../../../platform/format';
import type { TFunction } from 'i18next';
import type { LegalDocument } from '../api';
import { EXPIRY_SOON_DAYS } from './LegalBadges';

type Tone = 'neutral' | 'success' | 'warning' | 'danger' | 'info';
export type TimelineEvent = { key: string; at: string | null; label: string; detail?: string; tone: Tone; icon: LucideIcon; withTime?: boolean };

const DOT: Record<Tone, string> = {
  neutral: 'bg-surface-2 text-ink-muted border-line',
  success: 'bg-success-soft text-success-fg border-success/20',
  warning: 'bg-warning-soft text-warning-fg border-warning/25',
  danger: 'bg-danger-soft text-danger-fg border-danger/20',
  info: 'bg-info-soft text-info-fg border-info/20',
};

/**
 * Milestones of a legal document, built ONLY from the dates the API returns (issued, effective, created, verified, expiry) plus the current status.
 * The API keeps no revoke / supersede date, so those show as the current state without a date – never an invented one.
 * Dated events are sorted by date; undated state events come last.
 */
export function timelineEvents(d: LegalDocument, t: TFunction): TimelineEvent[] {
  const out: TimelineEvent[] = [];
  out.push({ key: 'issued', at: d.issuedDate, label: t('legal.timeline.issued'), detail: d.issuedBy, tone: 'neutral', icon: Stamp });
  if (d.effectiveFrom) out.push({ key: 'effective', at: d.effectiveFrom, label: t('legal.timeline.effective'), tone: 'neutral', icon: CalendarCheck });
  out.push({ key: 'created', at: d.createdAt, label: t('legal.timeline.created'), detail: d.createdBy ? t('legal.timeline.byUser', { id: d.createdBy }) : undefined,
    tone: 'neutral', icon: FilePlus2, withTime: true });
  if (d.verifiedAt) out.push({ key: 'verified', at: d.verifiedAt, label: t('legal.timeline.verified'),
    detail: d.verifiedBy ? t('legal.timeline.byUser', { id: d.verifiedBy }) : undefined, tone: 'success', icon: BadgeCheck, withTime: true });
  if (d.expiryDate) out.push({ key: 'expiry', at: d.expiryDate, label: d.isExpired ? t('legal.timeline.expired') : t('legal.timeline.expires'),
    detail: !d.isExpired && d.daysToExpiry !== null ? t('legal.daysLeft', { count: d.daysToExpiry }) : undefined,
    tone: d.isExpired ? 'danger' : d.daysToExpiry !== null && d.daysToExpiry <= EXPIRY_SOON_DAYS ? 'warning' : 'neutral', icon: d.isExpired ? CalendarX : CalendarClock });
  out.sort((a, b) => (a.at ?? '').slice(0, 10).localeCompare((b.at ?? '').slice(0, 10)));
  if (d.status === 'SUPERSEDED') out.push({ key: 'superseded', at: null, label: t('legal.timeline.superseded'),
    detail: d.supersededById ? t('legal.timeline.supersededBy', { id: d.supersededById }) : undefined, tone: 'info', icon: Replace });
  if (d.status === 'REVOKED') out.push({ key: 'revoked', at: null, label: t('legal.timeline.revoked'), tone: 'danger', icon: Ban });
  return out;
}

/** Vertical timeline of a legal document (local to the legal module; candidate for promotion as a generic Timeline). */
export function DocumentTimeline({ doc }: { doc: LegalDocument }) {
  const { t } = useTranslation();
  const events = timelineEvents(doc, t);
  return (
    <div>
      <ol className="relative flex flex-col gap-4" aria-label={t('legal.timeline.title')}>
        {events.map((e, i) => {
          const Icon = e.icon;
          return (
            <li key={e.key} className="relative flex gap-3">
              {i < events.length - 1 && <span aria-hidden className="absolute left-[0.9375rem] top-8 h-[calc(100%-1rem)] w-px bg-line" />}
              <span aria-hidden className={cx('relative z-[1] inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full border', DOT[e.tone])}>
                <Icon className="h-4 w-4" />
              </span>
              <div className="min-w-0 pt-1">
                <div className="text-sm font-medium text-ink">{e.label}</div>
                <div className="text-caption text-ink-muted">
                  {e.at ? <span className="num">{e.withTime ? formatDateTime(e.at) : formatDate(e.at)}</span> : t('legal.timeline.noDate')}
                  {e.detail && <> · {e.detail}</>}
                </div>
              </div>
            </li>
          );
        })}
      </ol>
      <p className="mt-3 text-caption text-ink-muted">{t('legal.timeline.hint')}</p>
    </div>
  );
}
