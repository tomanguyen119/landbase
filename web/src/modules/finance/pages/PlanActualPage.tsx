import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, ErrorState, Loading, PageHeader, MonthInput } from '../../../design-system';
import { monthLabel } from '../../../design-system/DateInput';
import { CostCodePicker, ProjectPicker } from '../../../platform/pickers';
import { usePlanActual } from '../api';
import { inputCls } from './shared';

const money = (v: number | null | undefined) => (v === null || v === undefined ? '—' : new Intl.NumberFormat('vi-VN').format(v));
/** A month with nothing planned or paid reads as a quiet dash, so the months that carry money stand out. */
const cell = (v: number | null | undefined) => (v ? money(v) : <span className="text-ink-subtle">—</span>);

/** Plan vs actual cash flow (ADR-097): planned installments / purchase orders (ADR-052) next to confirmed receipts and payments, by month. */
export function PlanActualPage() {
  const { t } = useTranslation();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [projectId, setProjectId] = useState<number | null>(null);
  const [costCode, setCostCode] = useState<string | null>(null);
  const pa = usePlanActual({ from: from ? `${from}-01` : undefined, to: to ? `${to}-01` : undefined, projectId: projectId ?? undefined,
    costCode: costCode ?? undefined });
  return (
    <>
      <PageHeader title={t('fin.planActualTitle')}><p className="text-sm text-ink-muted">{t('fin.planActualHint')}</p></PageHeader>
      <Card>
        <div className="mb-3 flex flex-wrap items-end gap-2 text-sm">
          <label className="grid gap-1 font-medium">{t('fin.fromMonth')}<MonthInput className={`${inputCls} h-9 w-48`} value={from} onChange={(e) => setFrom(e.target.value)} /></label>
          <label className="grid gap-1 font-medium">{t('fin.toMonth')}<MonthInput className={`${inputCls} h-9 w-48`} value={to} onChange={(e) => setTo(e.target.value)} /></label>
          <ProjectPicker className="w-56" label={t('pickers.label.project')} value={projectId} onChange={setProjectId} />
          <CostCodePicker className="w-56" label={t('fin.costCode')} projectId={projectId} value={costCode} onChange={setCostCode} />
        </div>
        {pa.isPending ? <Loading /> : pa.isError ? <ErrorState error={pa.error} onRetry={() => void pa.refetch()} /> : (
          <>
            {!pa.data.actualVisible && <p className="mb-2 text-sm text-ink-muted">{t('fin.actualHidden')}</p>}
            {(!pa.data.planInVisible || !pa.data.planOutVisible) && <p className="mb-2 text-sm text-ink-muted">{t('fin.planHidden')}</p>}
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('fin.month')}</th><th className="text-right">{t('fin.plannedIn')}</th>
                <th className="text-right">{t('fin.actualIn')}</th><th className="text-right">{t('fin.plannedOut')}</th><th className="text-right">{t('fin.actualOut')}</th></tr></thead>
              <tbody className="tabular-nums">{pa.data.months.map((m) => (
                <tr key={m.month} className="border-t border-line"><td>{monthLabel(m.month.slice(0, 7)) || m.month}</td><td className="text-right">{cell(m.plannedIn)}</td>
                  <td className="text-right">{cell(m.actualIn)}</td><td className="text-right">{cell(m.plannedOut)}</td><td className="text-right">{cell(m.actualOut)}</td></tr>
              ))}</tbody>
              {pa.data.months.length > 1 && (
                <tfoot className="tabular-nums"><tr className="border-t-2 border-line font-semibold text-ink"><td>{t('fin.total')}</td>
                  {(['plannedIn', 'actualIn', 'plannedOut', 'actualOut'] as const).map((k) => (
                    <td key={k} className="text-right">{money(pa.data.months.reduce((a, m) => a + (m[k] ?? 0), 0))}</td>))}</tr></tfoot>
              )}
            </table>
            {pa.data.actualByCostCode.length > 0 && (
              <table className="mt-4 w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('fin.costCode')}</th><th className="text-right">{t('fin.actualOut')}</th></tr></thead>
                <tbody>{pa.data.actualByCostCode.map((c) => (
                  <tr key={c.costCode ?? '-'} className="border-t border-line"><td>{c.costCode ?? t('fin.noCostCode')}</td><td className="text-right tabular-nums">{money(c.actualOut)}</td></tr>
                ))}</tbody>
              </table>
            )}
            <p className="mt-3 text-xs text-ink-muted">{t('fin.planActualNote')}</p>
          </>
        )}
      </Card>
    </>
  );
}
