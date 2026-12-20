import { useTranslation } from 'react-i18next';
import { Badge, Card, DataTable, type DataColumn } from '../../../design-system';
import { formatFull } from '../../../design-system/charts';
import { formatNumber } from '../../../platform/format';
import { pct, useCompareCases, type CaseComparison } from '../analytics';

/** Base-scenario metrics of the selected cases side by side (approved snapshot when frozen, else the latest one) – ADR-102. */
export function CaseComparisonCard({ ids }: { ids: number[] }) {
  const { t } = useTranslation();
  const q = useCompareCases(ids);
  const none = <span className="text-caption text-ink-subtle">—</span>;
  const columns: DataColumn<CaseComparison>[] = [
    { key: 'no', header: t('ivm.caseNo'), value: (c) => c.caseNo,
      cell: (c) => <><span className="font-mono">{c.caseNo}</span><div className="text-caption text-ink-muted">{c.title}</div>
        {!c.base && <div className="text-caption text-ink-subtle">{t('ivmAnalytics.noSnapshot')}</div>}</> },
    { key: 'discount', header: t('ivmAnalytics.discount'), numeric: true, value: (c) => c.discountRatePct, cell: (c) => (c.base ? pct(c.discountRatePct) : none) },
    { key: 'npv', header: 'NPV', numeric: true, sortable: true, value: (c) => c.base?.npv ?? null, cell: (c) => (c.base ? formatFull(c.base.npv, 'VND') : none) },
    { key: 'irr', header: 'IRR', numeric: true, sortable: true, value: (c) => c.base?.irrAnnualPct ?? null,
      cell: (c) => (!c.base ? none : c.base.irrStatus === 'OK' ? pct(c.base.irrAnnualPct) : t(`ivmAnalytics.irr.${c.base.irrStatus}`, { roots: '' })) },
    { key: 'payback', header: t('ivmAnalytics.metric.payback'), numeric: true, value: (c) => c.base?.paybackYears ?? null,
      cell: (c) => (!c.base ? none : c.base.paybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: formatNumber(c.base.paybackYears) })) },
    { key: 'breakEven', header: t('ivmAnalytics.metric.breakEven'), numeric: true, value: (c) => c.base?.breakEvenSellThroughPct ?? null,
      cell: (c) => (c.base ? pct(c.base.breakEvenSellThroughPct) : none) },
    { key: 'peak', header: t('ivmAnalytics.metric.peakFunding'), numeric: true, sortable: true, value: (c) => c.base?.peakFunding ?? null,
      cell: (c) => (c.base ? formatFull(c.base.peakFunding, 'VND') : none) },
    { key: 'state', header: <span className="sr-only">{t('ivm.statusCol')}</span>, headerLabel: t('ivm.statusCol'),
      cell: (c) => <div className="flex flex-col gap-1">{c.frozen && <Badge size="sm" tone="success">{t('ivmAnalytics.frozen')}</Badge>}
        {c.stale && <Badge size="sm" tone="warning">{t('ivmAnalytics.stale')}</Badge>}</div> },
  ];
  return (
    <Card title={t('ivmAnalytics.compareTitle')} className="mt-4" padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('ivmAnalytics.compareNote')}</p>}>
      <DataTable caption={t('ivmAnalytics.compareTitle')} columns={columns} rows={q.data ?? []} rowKey={(c) => c.caseId} loading={q.isPending}
        error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} />
    </Card>
  );
}
