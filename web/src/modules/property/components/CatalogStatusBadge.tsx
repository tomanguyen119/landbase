import { useTranslation } from 'react-i18next';
import { Badge, type Tone } from '../../../design-system';

const TONES: Record<string, Tone> = { APPROVED: 'success', PENDING_APPROVAL: 'warning', REJECTED: 'danger', RETIRED: 'neutral', DRAFT: 'neutral' };

/** Status of a catalogue item that goes through approval (sales policy, payment method): DRAFT → PENDING_APPROVAL → APPROVED → RETIRED. */
export function CatalogStatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <Badge size="sm" tone={TONES[status] ?? 'neutral'} dot>{t(`policy.statuses.${status}`, { defaultValue: status })}</Badge>;
}
