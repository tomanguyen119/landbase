import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { cumulativeNet, useCashFlow, useProjectOptions } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const money = (v: number | null) => (v === null ? '—' : new Intl.NumberFormat('vi-VN').format(v));

/** Expected cash flow (ADR-052): outstanding installments in, open purchase orders out; each side only with its permission. */
export function CashFlowPage() {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | undefined>();
  const [months, setMonths] = useState(12);
  const projects = useProjectOptions();
  const cf = useCashFlow({ projectId, months });
  const cum = cf.data ? cumulativeNet(cf.data.months) : [];

  return (
    <>
      <PageHeader title={t('cashFlow.title')} />
      <Card>
        <div className="mb-3 flex flex-wrap gap-2">
          <select className={select} aria-label={t('cashFlow.project')} value={projectId ?? ''} onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)}>
            <option value="">{t('cashFlow.allProjects')}</option>
            {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
          </select>
          <select className={select} aria-label={t('cashFlow.horizon')} value={months} onChange={(e) => setMonths(Number(e.target.value))}>
            {[6, 12, 24, 36].map((n) => <option key={n} value={n}>{t('cashFlow.monthsN', { n })}</option>)}
          </select>
        </div>
        {cf.isPending ? <Loading /> : cf.isError ? <ErrorState error={cf.error} onRetry={() => void cf.refetch()} /> : (
          <>
            {!cf.data.inflowVisible && <p className="mb-2 text-sm text-ink-muted">{t('cashFlow.inflowHidden')}</p>}
            {!cf.data.outflowVisible && <p className="mb-2 text-sm text-ink-muted">{t('cashFlow.outflowHidden')}</p>}
            {!cf.data.inflowVisible && !cf.data.outflowVisible ? <EmptyState>{t('cashFlow.nothing')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('cashFlow.month')}</th><th className="text-right">{t('cashFlow.inflow')}</th>
                  <th className="text-right">{t('cashFlow.outflow')}</th><th className="text-right">{t('cashFlow.net')}</th><th className="text-right">{t('cashFlow.cumulative')}</th></tr></thead>
                <tbody>
                  <tr className="border-t border-line text-warning-fg"><td>{t('cashFlow.overdue')}</td><td className="text-right">{money(cf.data.overdueInflow)}</td>
                    <td className="text-right">{money(cf.data.overdueOutflow)}</td><td /><td /></tr>
                  {cf.data.months.map((m, i) => (
                    <tr key={m.month} className="border-t border-line"><td>{m.month}</td><td className="text-right">{money(m.expectedInflow)}</td>
                      <td className="text-right">{money(m.committedOutflow)}</td>
                      <td className={`text-right ${m.net !== null && m.net < 0 ? 'text-danger-fg' : ''}`}>{money(m.net)}</td>
                      <td className="text-right">{money(cum[i] ?? null)}</td></tr>
                  ))}
                </tbody>
              </table>
            )}
            <p className="mt-3 text-xs text-ink-muted">{t('cashFlow.note', { asOf: cf.data.asOf })}</p>
          </>
        )}
      </Card>
    </>
  );
}
