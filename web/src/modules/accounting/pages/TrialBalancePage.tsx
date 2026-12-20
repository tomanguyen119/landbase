import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useTrialBalance } from '../api';
import { businessToday, inputCls, money } from './shared';
import { DateInput } from '../../../design-system/DateInput';

/** Trial balance of posted entries: opening, movement in the range, closing, per account. */
export function TrialBalancePage() {
  const { t } = useTranslation();
  const [to, setTo] = useState(businessToday());
  const [from, setFrom] = useState(`${businessToday().slice(0, 7)}-01`);
  const q = useTrialBalance(from, to);
  return (
    <>
      <PageHeader title={t('gl.trialBalance')}><p className="text-sm text-ink-muted">{t('gl.tbHint')}</p></PageHeader>
      <div className="mb-3 flex gap-2">
        <DateInput className={inputCls} aria-label={t('gl.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <DateInput className={inputCls} aria-label={t('gl.to')} value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      <Card>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.rows.length === 0 ? <EmptyState>{t('gl.tbEmpty')}</EmptyState> : (
          <>
            <table className="w-full text-sm">
              <thead>
                <tr className="text-left text-ink-muted"><th rowSpan={2}>{t('gl.account')}</th><th colSpan={2} className="text-center">{t('gl.opening')}</th>
                  <th colSpan={2} className="text-center">{t('gl.movement')}</th><th colSpan={2} className="text-center">{t('gl.closing')}</th></tr>
                <tr className="text-right text-ink-muted">{[1, 2, 3].flatMap((n) => [<th key={`d${n}`}>{t('gl.debit')}</th>, <th key={`c${n}`}>{t('gl.credit')}</th>])}</tr>
              </thead>
              <tbody>
                {q.data.rows.map((r) => (
                  <tr key={r.accountId} className="border-t border-line text-right tabular-nums">
                    <td className="text-left"><span className="font-mono">{r.accountCode}</span> {r.accountName}</td>
                    <td>{money(r.openingDebit)}</td><td>{money(r.openingCredit)}</td><td>{money(r.periodDebit)}</td><td>{money(r.periodCredit)}</td>
                    <td>{money(r.closingDebit)}</td><td>{money(r.closingCredit)}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot><tr className="border-t border-line font-semibold text-right tabular-nums"><td className="text-left">{t('gl.total')}</td><td /><td />
                <td>{formatVnd(q.data.totalPeriodDebit)}</td><td>{formatVnd(q.data.totalPeriodCredit)}</td><td /><td /></tr></tfoot>
            </table>
            <p className={q.data.balanced ? 'mt-2 text-sm text-success' : 'mt-2 text-sm text-danger'}>{q.data.balanced ? t('gl.tbBalanced') : t('gl.tbUnbalanced')}</p>
          </>
        )}
      </Card>
    </>
  );
}
