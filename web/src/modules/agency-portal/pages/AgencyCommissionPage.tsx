import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Button, Card, DataTable, Drawer, EmptyState, ErrorState, Input, KeyFigures, Loading, MobileCardList, PageHeader, useToast, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDate, formatVnd } from '../../../platform/format';
import { CmStatus, LineTable, type Statement } from '../../../domain-ui/CommissionLines';
import { useMyLines, useMyStatement, useMyStatements, useRespond } from '../api';

/** My commission (ADR-076): own lines and the statements sent to me; I confirm or dispute a submitted statement. Amounts are before VAT. */
export function AgencyCommissionPage() {
  const { t } = useTranslation();
  const lines = useMyLines();
  const statements = useMyStatements();
  const [open, setOpen] = useState<number | null>(null);
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Statement>[] = [
    { key: 'no', header: t('commission.statement.no'), cell: (s) => (
      <button type="button" className="inline-flex min-h-11 items-center font-mono text-link hover:underline sm:min-h-0" onClick={() => setOpen(s.id)}>{s.statementNo}</button>
    ) },
    { key: 'period', header: t('commission.statement.period'), cell: (s) => <span className="num whitespace-nowrap">{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</span> },
    { key: 'total', header: t('commission.total'), numeric: true, cell: (s) => formatVnd(s.totalAmount) },
    { key: 'status', header: t('commission.statusLabel'), cell: (s) => <CmStatus status={s.status} t={t} /> },
    { key: 'response', header: t('commission.statement.agency'), value: (s) => (s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : '–') },
  ];
  return (
    <>
      <PageHeader title={t('commission.portal.title')} description={t('commission.portal.hint')} />
      {lines.data && lines.data.length > 0 && (() => {
        // sums of my own lines by state (amounts before VAT, as on the lines); reversed lines are left out (ui-polish 2026-12)
        const sum = (...st: string[]) => lines.data.filter((l) => st.includes(l.status)).reduce((a, l) => a + l.amount, 0);
        const n = (...st: string[]) => lines.data.filter((l) => st.includes(l.status)).length;
        return (
          <KeyFigures items={[
            { label: t('commission.status.EARNED'), value: formatVnd(sum('EARNED', 'IN_STATEMENT')), emphasis: true,
              hint: t('agencyPortal.lineCount', { count: n('EARNED', 'IN_STATEMENT') }) },
            { label: t('commission.status.PAID'), value: formatVnd(sum('PAID')), hint: t('agencyPortal.lineCount', { count: n('PAID') }) },
            { label: t('commission.status.PENDING'), value: formatVnd(sum('PENDING')), hint: t('agencyPortal.lineCount', { count: n('PENDING') }) },
          ]} />
        );
      })()}
      <Card title={t('commission.statement.list')} padding="none">
        {narrow ? (
          statements.isPending ? <Loading /> : statements.isError ? <div className="p-4"><ErrorState error={statements.error} /></div>
            : statements.data.length === 0 ? <EmptyState>{t('commission.statement.empty')}</EmptyState> : (
              <MobileCardList items={statements.data.map((s) => ({
                key: s.id, onClick: () => setOpen(s.id), selected: open === s.id, title: s.statementNo,
                subtitle: `${formatDate(s.periodFrom)} – ${formatDate(s.periodTo)}`,
                trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(s.totalAmount)}</span><CmStatus status={s.status} t={t} /></span>,
                detail: s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : undefined,
              }))} />
            )
        ) : <DataTable caption={t('commission.statement.list')} columns={columns} rows={statements.data ?? []} rowKey={(s) => s.id} loading={statements.isPending}
          error={statements.isError ? statements.error : undefined} empty={t('commission.statement.empty')} selectedKey={open}
          onRowClick={(s) => setOpen(s.id)} rowLabel={(s) => s.statementNo} />}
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
  const toast = useToast();
  const [note, setNote] = useState('');
  const sent = (label: string) => () => toast.show({ tone: 'success', title: t('agencyPortal.mobile.done', { action: label }) });
  // Quick view beside the list (side panel on desktop, full screen on phones); same content and actions as the former inline card.
  return (
    <Drawer open size="lg" onClose={onClose} title={q.data ? `${q.data.statementNo} · ${formatVnd(q.data.totalAmount)}` : t('commission.statement.title')}
      footer={q.data?.status === 'SUBMITTED' ? (
        <>
          <Button disabled={note.trim().length < 5} className="min-h-11 sm:min-h-8" onClick={() => respond.mutate({ id, action: 'dispute', note }, { onSuccess: sent(t('commission.portal.dispute')) })}>
            {t('commission.portal.dispute')}
          </Button>
          <Button variant="primary" className="min-h-11 sm:min-h-8" loading={respond.isPending}
            onClick={() => respond.mutate({ id, action: 'confirm', note: note || undefined }, { onSuccess: sent(t('commission.portal.confirm')) })}>
            {t('commission.portal.confirm')}
          </Button>
        </>
      ) : <Button onClick={onClose}>{t('app.close')}</Button>}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <div className="flex flex-col gap-3">
          <LineTable lines={q.data.lines} showPartner={false} />
          {q.data.status === 'SUBMITTED' && (
            <Input label={t('commission.portal.note')} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} />
          )}
          {respond.isError && <ErrorState error={respond.error} />}
        </div>
      )}
    </Drawer>
  );
}
