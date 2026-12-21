import type { ReactNode } from 'react';
import { cx } from '../design-system';
import { palette, type PaletteToken } from '../design-system/tokens';
import { useTheme } from '../platform/theme';
import { defaults } from './propertyStatus';

/**
 * Status pills for screens outside the modules that own the statuses (customer / agency portals): a sales stage wears the unit's palette
 * token, so "Đã ký hợp đồng" is the same indigo as its Bảng hàng tile; other states use the semantic tones. The label is passed in.
 */
/** Deal (transaction) stages past the unit's own sales states: a handed-over or certified deal is still a won sale (indigo); the draft
 * contract stage sits with the deposit (purple). Ended deals keep the neutral pill. */
const DEAL_STAGE: Record<string, PaletteToken> = { CONTRACT_DRAFTING: 'purple', HANDED_OVER: 'indigo', CERTIFIED: 'indigo', COMPLETED: 'indigo' };

export function SalesStagePill({ status, children }: { status: string; children: ReactNode }) {
  const mode = useTheme((m) => m.mode);
  const token = (defaults.SALES as Record<string, { token: PaletteToken } | undefined>)[status]?.token ?? DEAL_STAGE[status];
  const style = token ? { color: palette[token][mode].fg, backgroundColor: palette[token][mode].bg } : undefined;
  return <span className={cx('lb-pill', !style && 'bg-surface-2 text-ink-muted')} style={style}>{children}</span>;
}

const installmentTone: Record<string, string> = {
  NOT_DUE: 'bg-surface-2 text-ink-muted', DUE: 'bg-warning-soft text-warning-fg', PARTIALLY_PAID: 'bg-info-soft text-info-fg',
  PAID: 'bg-success-soft text-success-fg', OVERDUE: 'bg-danger-soft text-danger-fg', WAIVED: 'bg-surface-2 text-ink-muted',
};
/** An installment of a payment schedule: not due (neutral), due (amber), partly paid (blue), paid (green), overdue (red). */
export function InstallmentPill({ status, children }: { status: string; children: ReactNode }) {
  return <span className={cx('lb-pill', installmentTone[status] ?? 'bg-surface-2 text-ink-muted')}>{children}</span>;
}

/** A plain semantic pill. */
export function TonePill({ tone = 'neutral', children }: { tone?: 'neutral' | 'success' | 'warning' | 'info' | 'danger' | 'signed'; children: ReactNode }) {
  const cls = { neutral: 'bg-surface-2 text-ink-muted', success: 'bg-success-soft text-success-fg', warning: 'bg-warning-soft text-warning-fg',
    info: 'bg-info-soft text-info-fg', danger: 'bg-danger-soft text-danger-fg', signed: 'bg-signed-soft text-signed-fg' }[tone];
  return <span className={cx('lb-pill', cls)}>{children}</span>;
}
