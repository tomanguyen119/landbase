import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import { palette } from '../../../design-system/tokens';
import { defaults } from '../../../domain-ui/propertyStatus';
import { useTheme } from '../../../platform/theme';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

const tone: Record<string, string> = {
  ACTIVE: 'bg-info-soft text-info-fg', HOLD: 'bg-info-soft text-info-fg', BOOKED: 'bg-success-soft text-success-fg', DEPOSITED: 'bg-success-soft text-success-fg',
  CONVERTED: 'bg-success-soft text-success-fg', ISSUED: 'bg-info-soft text-info-fg', ACCEPTED: 'bg-success-soft text-success-fg', PAID: 'bg-success-soft text-success-fg',
  PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', PENDING_PAYMENT: 'bg-warning-soft text-warning-fg', DRAFT: 'bg-surface-2 text-ink-muted',
  EXPIRED: 'bg-surface-2 text-ink-muted', RELEASED: 'bg-surface-2 text-ink-muted', SUPERSEDED: 'bg-surface-2 text-ink-muted',
  CANCELLED: 'bg-surface-2 text-ink-muted', REJECTED: 'bg-danger-soft text-danger-fg', APPROVED: 'bg-success-soft text-success-fg',
  COMPLETED: 'bg-success-soft text-success-fg', SWAPPED_OUT: 'bg-surface-2 text-ink-muted',
};

/** Transaction stages that are also the unit's sales status wear the unit's palette token (08 §2.2), so a pill matches its Bảng hàng tile. */
const SALES_STAGES = new Set(['HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_SIGNED']);

export function SalStatus({ status, t }: { status: string; t: TFunction }) {
  const mode = useTheme((m) => m.mode);
  const token = SALES_STAGES.has(status) ? defaults.SALES[status]?.token : undefined;
  const style = token ? { color: palette[token][mode].fg, backgroundColor: palette[token][mode].bg } : undefined;
  return <span className={cx('lb-pill', !style && (tone[status] ?? 'bg-surface-2'))} style={style}>{t(`sal.status.${status}`, { defaultValue: status })}</span>;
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
