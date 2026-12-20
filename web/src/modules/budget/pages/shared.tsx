import type { TFunction } from 'i18next';
import { Badge, Input, type Tone } from '../../../design-system';
import type { LineInput } from '../api';
import { CostCodePicker } from '../../../platform/pickers';
import { LedgerTable } from '../components/LedgerTable';

export const emptyLine = (): LineInput => ({ costCode: '', description: '', amount: '' });

const tone: Record<string, Tone> = { DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'success', SUPERSEDED: 'neutral', CANCELLED: 'neutral' };
export function BudStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} size="sm">{t(`bud.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Editable budget lines (cost code searched in the project's budgets, free text allowed; ADR-105). */
export function LinesEditor({ rows, onChange, t }: { rows: LineInput[]; onChange: (r: LineInput[]) => void; t: TFunction }) {
  const set = (i: number, p: Partial<LineInput>) => onChange(rows.map((r, n) => (n === i ? { ...r, ...p } : r)));
  return (
    <LedgerTable caption={t('bud.lines')} rows={rows} rowKey={(_, i) => i} columns={[
      { key: 'code', header: t('bud.costCode'), width: '11rem', cell: (r, i) => (
        <CostCodePicker hideLabel className="w-40" label={t('bud.costCode')} placeholder="" value={r.costCode || null}
          onChange={(v, o) => set(i, { costCode: v ?? '', ...(o?.label && !r.description ? { description: o.label } : {}) })} />) },
      { key: 'desc', header: t('bud.description'), cell: (r, i) => (
        <Input hideLabel label={t('bud.description')} value={r.description} onChange={(e) => set(i, { description: e.target.value })} />) },
      { key: 'amount', header: t('bud.amount'), numeric: true, width: '11rem', cell: (r, i) => (
        <Input hideLabel numeric className="w-40" inputMode="numeric" label={t('bud.amount')} value={r.amount} onChange={(e) => set(i, { amount: e.target.value })} />) },
    ]} />
  );
}
