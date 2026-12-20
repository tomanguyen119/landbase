import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Card, DatePicker, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { LedgerTable } from '../components/LedgerTable';
import { useTrialBalance, type TrialBalance } from '../api';
import { businessToday, money } from './shared';

/** Trial balance of posted entries: opening, movement in the range, closing, per account. */
export function TrialBalancePage() {
  const { t } = useTranslation();
  const [to, setTo] = useState(businessToday());
  const [from, setFrom] = useState(`${businessToday().slice(0, 7)}-01`);
  const q = useTrialBalance(from, to);
  const dc = (prefix: string, d: (r: Row) => number, c: (r: Row) => number) => [
    { key: `${prefix}d`, header: t('gl.debit'), numeric: true, cell: (r: Row) => money(d(r)) },
    { key: `${prefix}c`, header: t('gl.credit'), numeric: true, cell: (r: Row) => money(c(r)) },
  ];
  return (
    <>
      <PageHeader title={t('gl.trialBalance')} description={t('gl.tbHint')} toolbar={
        <div className="flex flex-wrap items-end gap-3">
          <DatePicker className="w-44" label={t('gl.from')} value={from} onChange={setFrom} />
          <DatePicker className="w-44" label={t('gl.to')} value={to} onChange={setTo} />
        </div>} />
      <Card padding={q.data && q.data.rows.length > 0 ? 'none' : 'md'} footer={q.data && q.data.rows.length > 0 ? (
        <div role="status" className="mr-auto">
          <Badge tone={q.data.balanced ? 'success' : 'danger'} dot>{q.data.balanced ? t('gl.tbBalanced') : t('gl.tbUnbalanced')}</Badge>
        </div>) : undefined}>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.rows.length === 0 ? <EmptyState>{t('gl.tbEmpty')}</EmptyState> : (
          <LedgerTable<Row> caption={t('gl.trialBalance')} rows={q.data.rows} rowKey={(r) => r.accountId}
            groups={[{ key: 'a', label: '', span: 1 }, { key: 'o', label: t('gl.opening'), span: 2 }, { key: 'm', label: t('gl.movement'), span: 2 },
              { key: 'c', label: t('gl.closing'), span: 2 }]}
            columns={[
              { key: 'account', header: t('gl.account'), cell: (r) => <><span className="num font-mono">{r.accountCode}</span> {r.accountName}</> },
              ...dc('o', (r) => r.openingDebit, (r) => r.openingCredit),
              ...dc('p', (r) => r.periodDebit, (r) => r.periodCredit),
              ...dc('c', (r) => r.closingDebit, (r) => r.closingCredit),
            ]}
            totals={[{ key: 'total', cells: { account: t('gl.total'), pd: formatVnd(q.data.totalPeriodDebit), pc: formatVnd(q.data.totalPeriodCredit) } }]} />
        )}
      </Card>
    </>
  );
}

type Row = TrialBalance['rows'][number];
