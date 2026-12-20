import { BadgeCheck, Ban, CalendarCheck, CalendarClock, CalendarX, FilePlus2, Replace, Stamp, type LucideIcon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Timeline, type TimelineTone } from '../../../design-system';
import { formatDate, formatDateTime } from '../../../platform/format';
import type { TFunction } from 'i18next';
import type { LegalDocument } from '../api';
import { EXPIRY_SOON_DAYS } from './LegalBadges';

export type TimelineEvent = { key: string; at: string | null; label: string; detail?: string; tone: TimelineTone; icon: LucideIcon; withTime?: boolean };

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

/** Vertical timeline of a legal document: the legal milestones mapped onto the design-system Timeline. */
export function DocumentTimeline({ doc }: { doc: LegalDocument }) {
  const { t } = useTranslation();
  const items = timelineEvents(doc, t).map((e) => {
    const Icon = e.icon;
    return {
      key: e.key, title: e.label, tone: e.tone, icon: <Icon />,
      meta: (
        <span>
          {e.at ? <span className="num">{e.withTime ? formatDateTime(e.at) : formatDate(e.at)}</span> : t('legal.timeline.noDate')}
          {e.detail && <> · {e.detail}</>}
        </span>
      ),
    };
  });
  return (
    <div>
      <Timeline variant="icon" label={t('legal.timeline.title')} items={items} />
      <p className="mt-3 text-caption text-ink-muted">{t('legal.timeline.hint')}</p>
    </div>
  );
}
