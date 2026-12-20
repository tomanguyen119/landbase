import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { CmStatus, LineTable } from '../../../domain-ui/CommissionLines';
import { useMyLines, useMyStatement, useMyStatements, useRespond } from '../api';

/** My commission (ADR-076): own lines and the statements sent to me; I confirm or dispute a submitted statement. Amounts are before VAT. */
export function AgencyCommissionPage() {
  const { t } = useTranslation();
  const lines = useMyLines();
  const statements = useMyStatements();
  const [open, setOpen] = useState<number | null>(null);
  return (
    <>
      <PageHeader title={t('commission.portal.title')} />
      {lines.data && lines.data.length > 0 && (() => {
        // sums of my own lines by state (amounts before VAT, as on the lines); reversed lines are left out
        const sum = (...st: string[]) => lines.data.filter((l) => st.includes(l.status)).reduce((a, l) => a + l.amount, 0);
        const n = (...st: string[]) => lines.data.filter((l) => st.includes(l.status)).length;
        return (
          <KeyFigures items={[
            { label: t('commission.status.EARNED'), value: formatVnd(sum('EARNED', 'IN_STATEMENT')), emphasis: true, hint: t('agencyPortal.lineCount', { count: n('EARNED', 'IN_STATEMENT') }) },
            { label: t('commission.status.PAID'), value: formatVnd(sum('PAID')), hint: t('agencyPortal.lineCount', { count: n('PAID') }) },
            { label: t('commission.status.PENDING'), value: formatVnd(sum('PENDING')), hint: t('agencyPortal.lineCount', { count: n('PENDING') }) },
          ]} />
        );
      })()}
      <p className="mb-3 text-sm text-ink-muted">{t('commission.portal.hint')}</p>
      <Card title={t('commission.statement.list')}>
        {statements.isPending ? <Loading /> : statements.isError ? <ErrorState error={statements.error} /> : statements.data.length === 0
          ? <EmptyState>{t('commission.statement.empty')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={statements.data.map((s) => ({
              key: s.id, onClick: () => setOpen(s.id), title: s.statementNo, subtitle: `${formatDate(s.periodFrom)} – ${formatDate(s.periodTo)}`,
              trailing: <span className="flex flex-col items-end gap-1"><span className="font-medium text-ink tabular-nums">{formatVnd(s.totalAmount)}</span><CmStatus status={s.status} t={t} /></span>,
              detail: s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : undefined,
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('commission.statement.no')}</th><th>{t('commission.statement.period')}</th><th className="text-right">{t('commission.total')}</th>
                <th>{t('commission.statusLabel')}</th><th>{t('commission.statement.agency')}</th>
              </tr></thead>
              <tbody>
                {statements.data.map((s) => (
                  <tr key={s.id} className="border-t border-line">
                    <td><button type="button" className="font-mono text-link hover:underline" onClick={() => setOpen(s.id)}>{s.statementNo}</button></td>
                    <td>{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</td><td className="text-right">{formatVnd(s.totalAmount)}</td>
                    <td><CmStatus status={s.status} t={t} /></td><td>{s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : '–'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
      </Card>
      {open !== null && <MyStatement id={open} onClose={() => setOpen(null)} />}
      <Card className="mt-4" title={t('commission.lines.title')}>
        {lines.isPending ? <Loading /> : lines.isError ? <ErrorState error={lines.error} /> : lines.data.length === 0
          ? <EmptyState>{t('commission.lines.empty')}</EmptyState> : <LineTable lines={lines.data} showPartner={false} />}
      </Card>
    </>
  );
}

function MyStatement({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useMyStatement(id);
  const respond = useRespond();
  const [note, setNote] = useState('');
  return (
    <Card className="mt-4" title={q.data ? `${q.data.statementNo} · ${formatVnd(q.data.totalAmount)}` : t('commission.statement.title')}
      actions={<Button onClick={onClose}>{t('app.close')}</Button>}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <div className="flex flex-col gap-3">
          <LineTable lines={q.data.lines} showPartner={false} />
          {q.data.status === 'SUBMITTED' && (
            <div className="flex flex-wrap items-end gap-2">
              <label className="flex flex-1 flex-col gap-1 text-sm"><span>{t('commission.portal.note')}</span>
                <input className="rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm" value={note} maxLength={1000}
                  onChange={(e) => setNote(e.target.value)} />
              </label>
              <Button variant="primary" loading={respond.isPending} onClick={() => respond.mutate({ id, action: 'confirm', note: note || undefined })}>
                {t('commission.portal.confirm')}
              </Button>
              <Button disabled={note.trim().length < 5} onClick={() => respond.mutate({ id, action: 'dispute', note })}>{t('commission.portal.dispute')}</Button>
            </div>
          )}
          {respond.isError && <ErrorState error={respond.error} />}
        </div>
      )}
    </Card>
  );
}
