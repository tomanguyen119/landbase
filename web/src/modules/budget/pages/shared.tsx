import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import type { LineInput } from '../api';
import { CostCodePicker } from '../../../platform/pickers';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
export const emptyLine = (): LineInput => ({ costCode: '', description: '', amount: '' });

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', APPROVED: 'bg-success-soft text-success',
  SUPERSEDED: 'bg-surface-2 text-ink-muted', CANCELLED: 'bg-surface-2 text-ink-muted',
};
export function BudStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`bud.status.${status}`, { defaultValue: status })}</span>;
}

export function LinesEditor({ rows, onChange, t }: { rows: LineInput[]; onChange: (r: LineInput[]) => void; t: TFunction }) {
  const set = (i: number, p: Partial<LineInput>) => onChange(rows.map((r, n) => (n === i ? { ...r, ...p } : r)));
  return (
    <table className="w-full text-sm">
      <thead><tr className="text-left text-ink-muted"><th>{t('bud.costCode')}</th><th>{t('bud.description')}</th><th>{t('bud.amount')}</th></tr></thead>
      <tbody>
        {rows.map((r, i) => (
          <tr key={i}>
            <td><CostCodePicker hideLabel className="w-40" label={t('bud.costCode')} placeholder="" value={r.costCode || null}
              onChange={(v, o) => set(i, { costCode: v ?? '', ...(o?.label && !r.description ? { description: o.label } : {}) })} /></td>
            <td><input className={`${inputCls} w-full`} aria-label={t('bud.description')} value={r.description} onChange={(e) => set(i, { description: e.target.value })} /></td>
            <td><input className={`${inputCls} w-40 text-right`} inputMode="numeric" aria-label={t('bud.amount')} value={r.amount} onChange={(e) => set(i, { amount: e.target.value })} /></td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
