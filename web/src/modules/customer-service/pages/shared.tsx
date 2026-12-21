import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';
import { OverdueMark } from '../../../domain-ui/OverdueMark';

const tone: Record<string, Tone> = {
  NEW: 'warning', ASSIGNED: 'neutral', IN_PROGRESS: 'primary', WAITING_CUSTOMER: 'neutral', RESOLVED: 'success', CLOSED: 'neutral', CANCELLED: 'neutral',
};

/** Ticket status – Badge tones (text on *-soft uses the *-fg tokens). */
export function CsStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'}>{t(`cs.status.${status}`, { defaultValue: status })}</Badge>;
}

/** A missed SLA: the shared calm mark (dot, label, how long ago) – one quiet signal instead of a red badge per row (ui-polish 2026-12). */
export const Overdue = OverdueMark;
