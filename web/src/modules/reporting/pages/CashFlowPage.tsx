import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Card, cx, DataTable, EmptyState, ErrorState, FilterBar, Select, Skeleton, type DataColumn, PageHeader } from '../../../design-system';
import { BarChart, ChartFrame, formatCategory } from '../../../design-system/charts';
import { formatDate, formatNumber } from '../../../platform/format';
import { cumulativeNet, useCashFlow, useProjectOptions } from '../api';
import { ChartCard } from '../components/ChartCard';

const money = (v: number | null) => formatNumber(v);
type Row = { key: string; month: string | null; inflow: number | null; outflow: number | null; net: number | null; cumulative: number | null; overdue?: boolean };

/** Expected cash flow (ADR-052): outstanding installments in, open purchase orders out; each side only with its permission. */
export function CashFlowPage() {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | undefined>();
  const [months, setMonths] = useState(12);
  const projects = useProjectOptions();
  const cf = useCashFlow({ projectId, months });
  const cum = cf.data ? cumulativeNet(cf.data.months) : [];
  const d = cf.data;
  const rows: Row[] = d ? [
    { key: 'overdue', month: null, inflow: d.overdueInflow, outflow: d.overdueOutflow, net: null, cumulative: null, overdue: true },
    ...d.months.map((m, i) => ({ key: m.month, month: m.month, inflow: m.expectedInflow, outflow: m.committedOutflow, net: m.net, cumulative: cum[i] ?? null })),
  ] : [];
  const columns: DataColumn<Row>[] = [
    { key: 'month', header: t('cashFlow.month'), cell: (r) => r.overdue ? <Badge tone="warning" size="sm">{t('cashFlow.overdue')}</Badge> : <span className="num">{formatCategory(r.month!)}</span> },
    { key: 'in', header: t('cashFlow.inflow'), numeric: true, cell: (r) => <span className={cx(r.overdue && 'text-warning-fg')}>{money(r.inflow)}</span> },
    { key: 'out', header: t('cashFlow.outflow'), numeric: true, cell: (r) => <span className={cx(r.overdue && 'text-warning-fg')}>{money(r.outflow)}</span> },
    { key: 'net', header: t('cashFlow.net'), numeric: true, cell: (r) => r.overdue ? '' : <span className={cx(r.net !== null && r.net < 0 && 'text-danger-fg')}>{money(r.net)}</span> },
    { key: 'cum', header: t('cashFlow.cumulative'), numeric: true, cell: (r) => r.overdue ? '' : money(r.cumulative) },
  ];
  const series = d ? [
    ...(d.inflowVisible ? [{ key: 'in', label: t('cashFlow.inflow'), values: d.months.map((m) => m.expectedInflow) }] : []),
    ...(d.outflowVisible ? [{ key: 'out', label: t('cashFlow.outflow'), values: d.months.map((m) => m.committedOutflow) }] : []),
  ] : [];

  return (
    <>
      <PageHeader title={t('cashFlow.title')} description={t('cashFlow.description')} toolbar={(
        <FilterBar className="w-full">
          <Select label={t('cashFlow.project')} hideLabel className="w-full sm:w-72" value={projectId ?? ''} placeholder={t('cashFlow.allProjects')}
            options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))}
            onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)} />
          <Select label={t('cashFlow.horizon')} hideLabel className="w-full min-[420px]:w-36" value={months} onChange={(e) => setMonths(Number(e.target.value))}
            options={[6, 12, 24, 36].map((n) => ({ value: String(n), label: t('cashFlow.monthsN', { n }) }))} />
        </FilterBar>
      )} />
      {cf.isPending ? <Card><Skeleton lines={6} /></Card> : cf.isError ? <ErrorState error={cf.error} onRetry={() => void cf.refetch()} /> : (
        <div className="flex flex-col gap-4">
          {!cf.data.inflowVisible && <p className="text-sm text-ink-muted">{t('cashFlow.inflowHidden')}</p>}
          {!cf.data.outflowVisible && <p className="text-sm text-ink-muted">{t('cashFlow.outflowHidden')}</p>}
          {!cf.data.inflowVisible && !cf.data.outflowVisible ? <Card><EmptyState>{t('cashFlow.nothing')}</EmptyState></Card> : (
            <>
              <ChartCard title={t('cashFlow.chartTitle')} subtitle={t('cashFlow.chartSubtitle', { asOf: formatDate(cf.data.asOf) })}>
                <ChartFrame empty={cf.data.months.length === 0}>
                  <BarChart title={t('cashFlow.chartTitle')} data={{ categories: cf.data.months.map((m) => m.month), unit: 'VND', series }} />
                </ChartFrame>
              </ChartCard>
              <Card padding="none" title={t('cashFlow.tableTitle')} description={t('cashFlow.unit')}>
                <DataTable caption={t('cashFlow.title')} columns={columns} rows={rows} rowKey={(r) => r.key} />
              </Card>
            </>
          )}
          <p className="text-caption text-ink-muted">{t('cashFlow.note', { asOf: cf.data.asOf })}</p>
        </div>
      )}
    </>
  );
}
