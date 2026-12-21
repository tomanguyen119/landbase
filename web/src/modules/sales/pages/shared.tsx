import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

/** Status → badge tone (meaning is always in the text; the tone only reinforces it). */
const tone: Record<string, Tone> = {
  ACTIVE: 'info', HOLD: 'info', BOOKED: 'success', DEPOSITED: 'success', CONVERTED: 'success', ISSUED: 'info', ACCEPTED: 'success', PAID: 'success',
  PENDING_APPROVAL: 'warning', PENDING_PAYMENT: 'warning', DRAFT: 'neutral', EXPIRED: 'neutral', RELEASED: 'neutral', SUPERSEDED: 'neutral',
  CANCELLED: 'neutral', REJECTED: 'danger', APPROVED: 'success', COMPLETED: 'success', SWAPPED_OUT: 'neutral',
  // a signed deal wears the "Đã ký" indigo token, as on the contract and the unit's Bảng hàng tile (ui-polish 2026-12)
  CONTRACT_SIGNED: 'signed',
};

export function SalStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`sal.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Remaining hold time in words ("10 ngày 1 giờ", "3 giờ 5 phút", "12 phút"; "—" once over); the server decides expiry, this is only a display. */
export function formatRemaining(seconds: number): string {
  if (seconds <= 0) return '—';
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  if (d > 0) return h ? `${d} ngày ${h} giờ` : `${d} ngày`;
  if (h > 0) return m ? `${h} giờ ${m} phút` : `${h} giờ`;
  return `${m} phút`;
}

/** yyyy-MM-dd of today + days in the business time zone (UTC+7), for date defaults only; the server checks the deadlines. */
export function businessDatePlus(days: number, now: Date = new Date()): string {
  const d = new Date(now.getTime() + 7 * 3600_000 + days * 86_400_000);
  return d.toISOString().slice(0, 10);
}

/** Quotation actions a person may try in a status (the server checks them again). */
export function quotationActions(status: string, isExpired: boolean): ('issue' | 'accept' | 'cancel')[] {
  switch (status) {
    case 'DRAFT': return ['issue', 'cancel'];
    case 'PENDING_APPROVAL': return ['cancel'];
    case 'ISSUED': return isExpired ? ['cancel'] : ['accept', 'cancel'];
    default: return [];
  }
}

/** Change requests a person may start on a transaction (the server checks again): a booking is cancelled, a hold is released instead;
 *  a hold or booking may be swapped to another unit. Nothing while another request is open. */
export function changeRequestOptions(status: string, isActive: boolean, hasOpenRequest: boolean): ('cancel' | 'swap')[] {
  if (!isActive || hasOpenRequest) return [];
  const result: ('cancel' | 'swap')[] = [];
  if (status === 'BOOKED' || status === 'DEPOSITED') result.push('cancel');
  if (status === 'HOLD' || status === 'BOOKED') result.push('swap');
  return result;
}

/** A request is open while it is a draft or waiting for approval. */
export const isOpenRequest = (status: string) => status === 'DRAFT' || status === 'PENDING_APPROVAL';
