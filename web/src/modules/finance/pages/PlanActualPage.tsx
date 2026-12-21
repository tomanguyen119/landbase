import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, controlCls, ErrorState, FormField, LedgerTable, Loading, MonthInput, PageHeader } from '../../../design-system';
import { monthLabel } from '../../../design-system/DateInput';
import { formatNumber } from '../../../platform/format';
import { CostCodePicker, ProjectPicker } from '../../../platform/pickers';
import { positionRows, usePlanActual, useProjectPosition } from '../api';

/** A month with nothing planned or paid reads as a quiet dash, so the months that carry money stand out (ui-polish 2026-12). */
const cell = (v: number | null | undefined) => (v ? formatNumber(v) : <span className="text-ink-subtle">—</span>);
const SUMS = { pin: 'plannedIn', ain: 'actualIn', pout: 'plannedOut', aout: 'actualOut' } as const;
type Month = { plannedIn: number | null; actualIn: number | null; plannedOut: number | null; actualOut: number | null };
/** Column total; a column the user may not see (all null) stays "—". */
const sum = (months: Month[], k: keyof Month) => (months.every((m) => m[k] == null) ? null : months.reduce((a, m) => a + (m[k] ?? 0), 0));

/** Plan vs actual cash flow (ADR-097): planned installments / purchase orders (ADR-052) next to confirmed receipts and payments, by month. */
export function PlanActualPage() {
  const { t } = useTranslation();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [projectId, setProjectId] = useState<number | null>(null);
  const [costCode, setCostCode] = useState<string | null>(null);
  const position = useProjectPosition(projectId ?? undefined);
  const pa = usePlanActual({ from: from ? `${from}-01` : undefined, to: to ? `${to}-01` : undefined, projectId: projectId ?? undefined,
    costCode: costCode ?? undefined });
  return (
    <>
      <PageHeader title={t('fin.planActualTitle')} description={t('fin.planActualHint')} toolbar={
        <div role="search" aria-label={t('fin.planActualTitle')} className="flex w-full flex-wrap items-end gap-3">
          <FormField className="w-48" label={t('fin.fromMonth')}>
            {(p) => <MonthInput {...p} className={`${controlCls} w-full`} value={from} onChange={(e) => setFrom(e.target.value)} />}
          </FormField>
          <FormField className="w-48" label={t('fin.toMonth')}>
            {(p) => <MonthInput {...p} className={`${controlCls} w-full`} value={to} onChange={(e) => setTo(e.target.value)} />}
          </FormField>
          <ProjectPicker className="w-56" label={t('pickers.label.project')} value={projectId} onChange={setProjectId} />
          <CostCodePicker className="w-56" label={t('fin.costCode')} projectId={projectId} value={costCode} onChange={setCostCode} />
        </div>} />
      {projectId !== null && (
        <div className="mb-4 xl:mb-6">
          {position.isPending ? <Card><Loading /></Card> : position.isError ? <Card><ErrorState error={position.error} onRetry={() => void position.refetch()} /></Card> : (
            <Card title={t('audit06.positionTitle')} padding="none" footer={
              <div className="mr-auto space-y-1 text-caption text-ink-muted">
                <p>{t('audit06.positionNote')}</p>
                {position.data.hiddenCount > 0 && <p>{t('audit06.hidden', { count: position.data.hiddenCount })}</p>}
                {position.data.notAvailable.map((x) => <p key={x}>{x}</p>)}
              </div>}>
              <LedgerTable caption={t('audit06.positionTitle')} rows={positionRows(position.data)} rowKey={(r) => r.key} columns={[
                { key: 'group', header: t('audit06.group'), cell: (r) => t(`audit06.groups.${r.group}`) },
                { key: 'figure', header: t('audit06.figure'), cell: (r) => (
                  <><span>{t(`audit06.rows.${r.key}`)}</span><div className="text-caption text-ink-muted">{t(`audit06.source.${r.key}`)}</div></>) },
                { key: 'value', header: t('audit06.value'), numeric: true, cell: (r) => (r.value === null ? t('audit06.noAccess') : formatNumber(r.value)) },
              ]} />
            </Card>
          )}
        </div>
      )}
      {pa.isPending ? <Card><Loading /></Card> : pa.isError ? <Card><ErrorState error={pa.error} onRetry={() => void pa.refetch()} /></Card> : (
        <div className="flex flex-col gap-4 xl:gap-6">
          {(!pa.data.actualVisible || !pa.data.planInVisible || !pa.data.planOutVisible) && (
            <div className="rounded-md border border-line bg-surface-2 px-3 py-2 text-sm text-ink-muted">
              {!pa.data.actualVisible && <p>{t('fin.actualHidden')}</p>}
              {(!pa.data.planInVisible || !pa.data.planOutVisible) && <p>{t('fin.planHidden')}</p>}
            </div>
          )}
          <Card title={t('fin.planActualTitle')} padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('fin.planActualNote')}</p>}>
            <LedgerTable caption={t('fin.planActualTitle')} rows={pa.data.months} rowKey={(m) => m.month}
              groups={[{ key: 'm', label: '', span: 1 }, { key: 'in', label: t('fin.in'), span: 2 }, { key: 'out', label: t('fin.out'), span: 2 }]}
              columns={[
                { key: 'month', header: t('fin.month'), cell: (m) => <span className="whitespace-nowrap" title={m.month}>{monthLabel(m.month.slice(0, 7)) || m.month}</span> },
                { key: 'pin', header: t('fin.plannedIn'), numeric: true, cell: (m) => cell(m.plannedIn) },
                { key: 'ain', header: t('fin.actualIn'), numeric: true, cell: (m) => cell(m.actualIn) },
                { key: 'pout', header: t('fin.plannedOut'), numeric: true, cell: (m) => cell(m.plannedOut) },
                { key: 'aout', header: t('fin.actualOut'), numeric: true, cell: (m) => cell(m.actualOut) },
              ]}
              totals={pa.data.months.length > 1 ? [{ key: 'sum', cells: {
                month: t('fin.total'),
                ...Object.fromEntries(Object.entries(SUMS).map(([col, k]) => [col, formatNumber(sum(pa.data.months, k))])),
              } }] : undefined} />
          </Card>
          {pa.data.actualByCostCode.length > 0 && (
            <Card title={t('fin.costCode')} padding="none">
              <LedgerTable caption={t('fin.costCode')} rows={pa.data.actualByCostCode} rowKey={(c) => c.costCode ?? '-'} columns={[
                { key: 'code', header: t('fin.costCode'), cell: (c) => (c.costCode ? <span className="font-mono">{c.costCode}</span> : t('fin.noCostCode')) },
                { key: 'out', header: t('fin.actualOut'), numeric: true, cell: (c) => formatNumber(c.actualOut) },
              ]} />
            </Card>
          )}
        </div>
      )}
    </>
  );
}
