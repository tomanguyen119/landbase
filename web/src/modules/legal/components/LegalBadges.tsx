import { CalendarClock, CircleAlert } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge, type Tone } from '../../../design-system';
import type { LegalDocument } from '../api';

const DOC_TONES: Record<string, Tone> = { DRAFT: 'neutral', VERIFIED: 'success', EXPIRED: 'danger', SUPERSEDED: 'info', REVOKED: 'danger' };
const CHECK_TONES: Record<string, Tone> = { PENDING: 'neutral', SATISFIED: 'success', NOT_APPLICABLE: 'info', REJECTED: 'danger' };
const DECISION_TONES: Record<string, Tone> = { PENDING_APPROVAL: 'warning', APPROVED: 'success', REJECTED: 'danger', CANCELLED: 'neutral' };

/** Days before expiry from which a document counts as "sắp hết hạn" in this screen (the same 30 days the sales gate warns with). */
export const EXPIRY_SOON_DAYS = 30;

export function DocStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge tone={DOC_TONES[status] ?? 'neutral'} dot>{t(`legal.docStatuses.${status}`, { defaultValue: status })}</Badge>;
}

export function CheckStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge tone={CHECK_TONES[status] ?? 'neutral'} dot>{t(`legal.checkStatuses.${status}`, { defaultValue: status })}</Badge>;
}

export function DecisionStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge size="sm" tone={DECISION_TONES[status] ?? 'neutral'}>{t(`legal.decisionStatuses.${status}`, { defaultValue: status })}</Badge>;
}

export type ExpiryState = 'expired' | 'soon' | null;
/** Only from what the API returns: no expiry date ⇒ no state; isExpired / daysToExpiry are computed by the server. */
export function expiryState(d: Pick<LegalDocument, 'expiryDate' | 'isExpired' | 'daysToExpiry'>): ExpiryState {
  if (!d.expiryDate) return null;
  if (d.isExpired) return 'expired';
  if (d.daysToExpiry !== null && d.daysToExpiry <= EXPIRY_SOON_DAYS) return 'soon';
  return null;
}

/** "Quá hạn" / "Sắp hết hạn" – rendered only for documents that have an expiry date. */
export function ExpiryBadge({ doc }: { doc: Pick<LegalDocument, 'expiryDate' | 'isExpired' | 'daysToExpiry'> }) {
  const { t } = useTranslation();
  const s = expiryState(doc);
  if (s === 'expired') return <Badge size="sm" tone="danger" icon={<CircleAlert aria-hidden />}>{t('legal.expiryBadge.expired')}</Badge>;
  if (s === 'soon') return <Badge size="sm" tone="warning" icon={<CalendarClock aria-hidden />}>{t('legal.expiryBadge.soon')}</Badge>;
  return null;
}
