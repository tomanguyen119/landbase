import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, Drawer, EmptyState, ErrorState, Input, Loading, PageHeader, useToast, type DataColumn } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { CmStatus, LineTable, type Statement } from '../../../domain-ui/CommissionLines';
import { useMyLines, useMyStatement, useMyStatements, useRespond } from '../api';

/** My commission (ADR-076): own lines and the statements sent to me; I confirm or dispute a submitted statement. Amounts are before VAT. */
export function AgencyCommissionPage() {
  const { t } = useTranslation();
  const lines = useMyLines();
  const statements = useMyStatements();
  const [open, setOpen] = useState<number | null>(null);
  const columns: DataColumn<Statement>[] = [
    { key: 'no', header: t('commission.statement.no'), cell: (s) => (
      <button type="button" className="inline-flex min-h-11 items-center font-mono text-primary hover:underline sm:min-h-0" onClick={() => setOpen(s.id)}>{s.statementNo}</button>
    ) },
    { key: 'period', header: t('commission.statement.period'), cell: (s) => <span className="num whitespace-nowrap">{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</span> },
    { key: 'total', header: t('commission.total'), numeric: true, cell: (s) => formatVnd(s.totalAmount) },
    { key: 'status', header: t('commission.statusLabel'), cell: (s) => <CmStatus status={s.status} t={t} /> },
    { key: 'response', header: t('commission.statement.agency'), value: (s) => (s.agencyResponse ? t(`commission.response.${s.agencyResponse}`) : '–') },
  ];
  return (
    <>
      <PageHeader title={t('commission.portal.title')} description={t('commission.portal.hint')} />
      <Card title={t('commission.statement.list')} padding="none">
        <DataTable caption={t('commission.statement.list')} columns={columns} rows={statements.data ?? []} rowKey={(s) => s.id} loading={statements.isPending}
          error={statements.isError ? statements.error : undefined} empty={t('commission.statement.empty')} selectedKey={open}
          onRowClick={(s) => setOpen(s.id)} rowLabel={(s) => s.statementNo} />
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
