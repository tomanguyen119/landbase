import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

const tone: Record<string, Tone> = {
  NEW: 'warning', ASSIGNED: 'neutral', IN_PROGRESS: 'primary', WAITING_CUSTOMER: 'neutral', RESOLVED: 'success', CLOSED: 'neutral', CANCELLED: 'neutral',
};

/** Ticket status – Badge tones (text on *-soft uses the *-fg tokens). */
export function CsStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'}>{t(`cs.status.${status}`, { defaultValue: status })}</Badge>;
}

export function Overdue({ show, label }: { show: boolean; label: string }) {
  return show ? <Badge tone="danger" dot className="ml-1">{label}</Badge> : null;
}
