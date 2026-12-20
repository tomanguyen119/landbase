import { useTranslation } from 'react-i18next';
import { Badge, type Tone } from '../../../design-system';

const parcelTone: Record<string, Tone> = { UNVERIFIED: 'warning', VERIFIED: 'success', DISPUTED: 'danger' };
const caseTone: Record<string, Tone> = { DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'success', CANCELLED: 'neutral' };

/** Legal (verification) status of a parcel: Chưa xác minh / Đã xác minh / Tranh chấp – text on the *-soft tint with the *-fg colour. */
export function ParcelStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge dot tone={parcelTone[status] ?? 'neutral'}>{t(`land.status.${status}`, { defaultValue: status })}</Badge>;
}

export function CaseStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge dot tone={caseTone[status] ?? 'neutral'}>{t(`ivm.status.${status}`, { defaultValue: status })}</Badge>;
}

export const PARCEL_STATUSES = Object.keys(parcelTone);
