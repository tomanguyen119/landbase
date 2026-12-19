import { useTranslation } from 'react-i18next';
import { Card, ErrorState, Loading } from '../../../design-system';
import { formatFull } from '../../../design-system/charts';
import { pct, useCompareCases } from '../analytics';

/** Base-scenario metrics of the selected cases side by side (approved snapshot when frozen, else the latest one) – ADR-102. */
export function CaseComparisonCard({ ids }: { ids: number[] }) {
  const { t } = useTranslation();
  const q = useCompareCases(ids);
  return (
    <Card title={t('ivmAnalytics.compareTitle')} className="mt-4">
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('ivm.caseNo')}</th><th className="text-right">{t('ivmAnalytics.discount')}</th>
            <th className="text-right">NPV</th><th className="text-right">IRR</th><th className="text-right">{t('ivmAnalytics.metric.payback')}</th>
            <th className="text-right">{t('ivmAnalytics.metric.breakEven')}</th><th className="text-right">{t('ivmAnalytics.metric.peakFunding')}</th><th /></tr></thead>
          <tbody>{q.data.map((c) => (
            <tr key={c.caseId} className="border-t border-line">
              <td className="font-mono">{c.caseNo}<div className="text-xs text-ink-muted">{c.title}</div></td>
              {c.base ? (
                <>
                  <td className="text-right">{pct(c.discountRatePct)}</td><td className="text-right tabular-nums">{formatFull(c.base.npv, 'VND')}</td>
                  <td className="text-right">{c.base.irrStatus === 'OK' ? pct(c.base.irrAnnualPct) : t(`ivmAnalytics.irr.${c.base.irrStatus}`, { roots: '' })}</td>
                  <td className="text-right">{c.base.paybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: c.base.paybackYears.toLocaleString('vi-VN') })}</td>
                  <td className="text-right">{pct(c.base.breakEvenSellThroughPct)}</td><td className="text-right tabular-nums">{formatFull(c.base.peakFunding, 'VND')}</td>
                </>
              ) : <td colSpan={6} className="text-right text-xs text-ink-subtle">{t('ivmAnalytics.noSnapshot')}</td>}
              <td className="text-xs">{c.frozen && <span className="text-success">{t('ivmAnalytics.frozen')}</span>}{c.stale && <span className="text-warning">{t('ivmAnalytics.stale')}</span>}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
      <p className="mt-2 text-xs text-ink-muted">{t('ivmAnalytics.compareNote')}</p>
    </Card>
  );
}
