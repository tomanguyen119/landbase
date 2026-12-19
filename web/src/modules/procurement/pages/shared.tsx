import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import { CostCodePicker } from '../../../platform/pickers';
import type { ItemInput } from '../api';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);
export const emptyItem = (): ItemInput => ({ description: '', unit: '', quantity: '', unitPrice: '' });

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', APPROVED: 'bg-success-soft text-success', CLOSED: 'bg-surface-2 text-ink-muted',
  CANCELLED: 'bg-surface-2 text-ink-muted', ISSUED: 'bg-primary-soft text-primary-dark', PARTIALLY_RECEIVED: 'bg-warning-soft text-warning',
  RECEIVED: 'bg-success-soft text-success', ACTIVE: 'bg-success-soft text-success', BLOCKED: 'bg-danger-soft text-danger',
};
export function PurStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`pur.status.${status}`, { defaultValue: status })}</span>;
}

/** Editable item rows (description, unit, quantity, unit price, cost code – searched in the budgets of the project, free text allowed; ADR-105). */
export function ItemsEditor({ rows, onChange, t, projectId }: { rows: ItemInput[]; onChange: (r: ItemInput[]) => void; t: TFunction; projectId?: number | null }) {
  const set = (i: number, p: Partial<ItemInput>) => onChange(rows.map((r, n) => (n === i ? { ...r, ...p } : r)));
  return (
    <table className="w-full text-sm">
      <thead><tr className="text-left text-ink-muted"><th>{t('pur.item')}</th><th>{t('pur.unit')}</th><th>{t('pur.qty')}</th><th>{t('pur.unitPrice')}</th><th>{t('pur.costCode')}</th></tr></thead>
      <tbody>
        {rows.map((r, i) => (
          <tr key={i}>
            <td><input className={`${inputCls} w-full`} aria-label={t('pur.item')} value={r.description} onChange={(e) => set(i, { description: e.target.value })} /></td>
            <td><input className={`${inputCls} w-20`} aria-label={t('pur.unit')} value={r.unit} onChange={(e) => set(i, { unit: e.target.value })} /></td>
            <td><input className={`${inputCls} w-24 text-right`} inputMode="decimal" aria-label={t('pur.qty')} value={r.quantity} onChange={(e) => set(i, { quantity: e.target.value })} /></td>
            <td><input className={`${inputCls} w-36 text-right`} inputMode="numeric" aria-label={t('pur.unitPrice')} value={r.unitPrice} onChange={(e) => set(i, { unitPrice: e.target.value })} /></td>
            <td><CostCodePicker hideLabel className="w-36" label={t('pur.costCode')} placeholder="" projectId={projectId} value={r.costCode || null}
              onChange={(v) => set(i, { costCode: v ?? '' })} /></td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
