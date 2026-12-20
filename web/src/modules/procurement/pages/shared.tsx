import type { TFunction } from 'i18next';
import { Badge, Input, type Tone } from '../../../design-system';
import { CostCodePicker } from '../../../platform/pickers';
import type { ItemInput } from '../api';
import { LedgerTable } from '../components/LedgerTable';

export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);
export const emptyItem = (): ItemInput => ({ description: '', unit: '', quantity: '', unitPrice: '' });

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'success', CLOSED: 'neutral', CANCELLED: 'neutral', ISSUED: 'primary', PARTIALLY_RECEIVED: 'warning',
  RECEIVED: 'success', ACTIVE: 'success', BLOCKED: 'danger',
};
export function PurStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} size="sm">{t(`pur.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Editable item rows (description, unit, quantity, unit price, cost code – searched in the budgets of the project, free text allowed; ADR-105). */
export function ItemsEditor({ rows, onChange, t, projectId }: { rows: ItemInput[]; onChange: (r: ItemInput[]) => void; t: TFunction; projectId?: number | null }) {
  const set = (i: number, p: Partial<ItemInput>) => onChange(rows.map((r, n) => (n === i ? { ...r, ...p } : r)));
  return (
    <LedgerTable caption={t('pur.items')} rows={rows} rowKey={(_, i) => i} columns={[
      { key: 'item', header: t('pur.item'), cell: (r, i) => (
        <Input hideLabel className="min-w-40" label={t('pur.item')} value={r.description} onChange={(e) => set(i, { description: e.target.value })} />) },
      { key: 'unit', header: t('pur.unit'), width: '6rem', cell: (r, i) => (
        <Input hideLabel className="w-20" label={t('pur.unit')} value={r.unit} onChange={(e) => set(i, { unit: e.target.value })} />) },
      { key: 'qty', header: t('pur.qty'), numeric: true, width: '7rem', cell: (r, i) => (
        <Input hideLabel numeric className="w-24" inputMode="decimal" label={t('pur.qty')} value={r.quantity} onChange={(e) => set(i, { quantity: e.target.value })} />) },
      { key: 'price', header: t('pur.unitPrice'), numeric: true, width: '10rem', cell: (r, i) => (
        <Input hideLabel numeric className="w-36" inputMode="numeric" label={t('pur.unitPrice')} value={r.unitPrice} onChange={(e) => set(i, { unitPrice: e.target.value })} />) },
      { key: 'code', header: t('pur.costCode'), width: '10rem', cell: (r, i) => (
        <CostCodePicker hideLabel className="w-36" label={t('pur.costCode')} placeholder="" projectId={projectId} value={r.costCode || null}
          onChange={(v) => set(i, { costCode: v ?? '' })} />) },
    ]} />
  );
}
