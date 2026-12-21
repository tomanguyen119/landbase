import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card, DataTable, ErrorState, FilterBar, Input, PageHeader, type DataColumn } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { ProjectPicker } from '../../../platform/pickers';
import { type SalesFunnel, useSalesFunnel } from '../api';

type Person = SalesFunnel['bySalesPerson'][number];

/**
 * ADR-116: the sales funnel of a period – leads → qualified → customers → opportunities → site visits → holds → deposits → contracts – with the
 * conversion rates and the figures of each sales person (KPI). Counts what happened in the period (not a cohort); a rate with nothing to divide by
 * shows a dash, never 0 %. Values are accepted-quotation totals of the deposits (not money received).
 */
/** A rate with nothing to divide by is a dash, never 0 %. */
const rateLabel = (pct: number | null | undefined) =>
  pct === null || pct === undefined ? '—' : `${pct.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} %`;

export function SalesFunnelPage() {
  const { t } = useTranslation();
  const [f, setF] = useState({ projectId: '', from: '', to: '' });
  const q = useSalesFunnel(f);
  const max = Math.max(1, ...(q.data?.stages ?? []).map((s) => s.count));
  const columns: DataColumn<Person>[] = [
    { key: 'user', header: t('audit05.funnel.salesUser'), cell: (p) => <span className="num">#{p.salesUserId}</span> },
    { key: 'holds', header: t('audit05.funnel.holds'), numeric: true, cell: (p) => p.holds },
    { key: 'deposits', header: t('audit05.funnel.deposits'), numeric: true, cell: (p) => p.deposits },
    { key: 'contracts', header: t('audit05.funnel.contracts'), numeric: true, cell: (p) => p.contractsSigned },
    { key: 'cancelled', header: t('audit05.funnel.cancelled'), numeric: true, cell: (p) => p.cancelled },
    { key: 'value', header: t('audit05.funnel.value'), numeric: true, cell: (p) => formatVnd(p.depositedValue) },
  ];
  return (
    <div>
      <PageHeader title={t('audit05.funnel.title')} description={t('audit05.funnel.description')}
        breadcrumb={<Link to="/app/transactions">{t('sal.transaction.list')}</Link>} />
      <FilterBar className="mb-3">
        <ProjectPicker className="w-56" label={t('audit05.opportunity.project')} placeholder={t('sal.all')}
          value={f.projectId ? Number(f.projectId) : null} onChange={(v) => setF({ ...f, projectId: v ? String(v) : '' })} />
        <Input label={t('audit05.funnel.from')} type="date" value={f.from} onChange={(e) => setF({ ...f, from: e.target.value })} />
        <Input label={t('audit05.funnel.to')} type="date" value={f.to} onChange={(e) => setF({ ...f, to: e.target.value })} />
      </FilterBar>
      {q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <div className="flex flex-col gap-4">
          <Card title={t('audit05.funnel.stages')} description={t('audit05.funnel.basis')}>
            <ol className="flex flex-col gap-1.5">
              {(q.data?.stages ?? []).map((s) => (
                <li key={s.code} className="grid grid-cols-[12rem_1fr_4rem] items-center gap-2 text-sm">
                  <span>{t(`audit05.funnel.stage.${s.code}`, { defaultValue: s.name })}</span>
                  <span className="h-3 rounded bg-surface-sunken" aria-hidden>
                    <span className="block h-3 rounded bg-accent" style={{ width: `${(100 * s.count) / max}%` }} />
                  </span>
                  <span className="num text-right">{s.count}</span>
                </li>
              ))}
            </ol>
          </Card>
          {q.data && (
            <Card title={t('audit05.funnel.rates')}>
              <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm md:grid-cols-3">
                <dt className="text-ink-muted">{t('audit05.funnel.leadToCustomer')}</dt><dd className="num">{rateLabel(q.data.rates.leadToCustomerPct)}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.leadToQualified')}</dt><dd className="num">{rateLabel(q.data.rates.leadToQualifiedPct)}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.opportunityWin')}</dt><dd className="num">{rateLabel(q.data.rates.opportunityWinPct)}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.holdToDeposit')}</dt><dd className="num">{rateLabel(q.data.rates.holdToDepositPct)}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.depositToContract')}</dt><dd className="num">{rateLabel(q.data.rates.depositToContractPct)}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.releasedOrExpired')}</dt><dd className="num">{q.data.holdsReleasedOrExpired}</dd>
                <dt className="text-ink-muted">{t('audit05.funnel.value')}</dt><dd className="num">{formatVnd(q.data.depositedValue)}</dd>
              </dl>
            </Card>
          )}
          <Card title={t('audit05.funnel.bySalesPerson')} padding="none">
            <DataTable caption={t('audit05.funnel.bySalesPerson')} columns={columns} rows={q.data?.bySalesPerson ?? []} rowKey={(p) => p.salesUserId}
              loading={q.isPending} empty={t('app.none')} />
          </Card>
        </div>
      )}
    </div>
  );
}
