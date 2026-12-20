import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Checkbox, DataTable, Dialog, ErrorState, FilterBar, PageHeader, Pagination, Select, cx, type DataColumn } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { AiDraftButton, AiDraftTextarea, useAiDraftAvailable } from '../../../domain-ui/AiDraft';
import { formatDate, formatVnd } from '../../../platform/format';
import { OPEN_INSTALLMENT_STATUSES, useAiDraftReminder, useInstallments, type InstallmentAging, type ReminderDraft } from '../api';
import { ColStatus } from './shared';

/**
 * Receivables by installment (ADR-021): open installments of current schedules in the user's projects, oldest due first, with days past due.
 * Read only – late interest is not computed (BQ-18). "Soạn tin nhắc nợ" (ADR-072) asks AI for a reminder text to copy; nothing is sent.
 */
export function ReceivablesPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [status, setStatus] = useState('');
  const [overdueOnly, setOverdueOnly] = useState(false);
  const [page, setPage] = useState(1);
  const q = useInstallments({ status: status || undefined, overdueOnly: overdueOnly || undefined, page, pageSize: 50 });
  const aiAvailable = useAiDraftAvailable();
  const canView = useCan('col.schedule.view');
  const canDraft = aiAvailable && canView;
  const draft = useAiDraftReminder();
  const [result, setResult] = useState<ReminderDraft | null>(null);
  const [text, setText] = useState('');
  const [copied, setCopied] = useState(false);
  const ask = (id: number) => {
    setCopied(false);
    draft.mutate(id, { onSuccess: (r) => { setResult(r); setText(r.draft); } });
  };
  const columns: DataColumn<InstallmentAging>[] = [
    { key: 'transaction', header: t('col.receipt.transaction'), cell: (i) => (
      <>
        <Link className="num text-primary underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.transactionNo ?? i.transactionId}</Link>
        <div className="num text-caption text-ink-muted">{i.scheduleNo}</div>
      </>
    ) },
    { key: 'name', header: t('col.installment.name'), cell: (i) => `${i.seqNo}. ${i.installmentName}` },
    { key: 'dueDate', header: t('col.installment.dueDate'), numeric: true, cell: (i) => (
      <>
        {i.dueDate ? formatDate(i.dueDate) : '—'}
        {i.daysPastDue > 0 && <div className="text-caption text-danger-fg">{t('col.receivable.daysPastDue', { days: i.daysPastDue })}</div>}
      </>
    ) },
    { key: 'due', header: t('col.installment.due'), numeric: true, cell: (i) => formatVnd(i.amountDue) },
    { key: 'paid', header: t('col.installment.paid'), numeric: true, cell: (i) => formatVnd(i.amountPaid) },
    { key: 'outstanding', header: t('col.installment.outstanding'), numeric: true, cell: (i) => <span className="font-medium text-ink">{formatVnd(i.outstanding)}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: (i) => <ColStatus status={i.status} t={t} /> },
    ...(canDraft ? [{ key: 'ai', header: <span className="sr-only">{t('aiDraft.reminder')}</span>, align: 'right' as const, cell: (i: InstallmentAging) => (
      i.dueDate && <AiDraftButton label={t('aiDraft.reminder')} loading={draft.isPending && draft.variables === i.id} onClick={() => ask(i.id)} />
    ) }] : []),
  ];
  return (
    <>
      <PageHeader title={t('col.receivable.title')} description={t('col.receivable.hint')} />
      <FilterBar className="mb-3" resultCount={q.data?.total ?? null}>
        <Select label={t('col.statusLabel')} hideLabel className="w-48" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
          placeholder={t('col.all')} options={OPEN_INSTALLMENT_STATUSES.map((s) => ({ value: s, label: t(`col.status.${s}`) }))} />
        <Checkbox label={t('col.receivable.overdueOnly')} checked={overdueOnly} onChange={(e) => { setOverdueOnly(e.target.checked); setPage(1); }} />
      </FilterBar>
      {q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <>
          <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:max-w-2xl">
            <div className="rounded-lg border border-line bg-surface p-4 shadow-card">
              <div className="text-caption text-ink-muted">{t('col.receivable.outstanding')}</div>
              <div className="num mt-1 text-title-sm text-ink">{q.data ? formatVnd(q.data.totals.outstanding) : '—'}</div>
            </div>
            <div className="rounded-lg border border-line bg-surface p-4 shadow-card">
              <div className="text-caption text-ink-muted">{t('col.receivable.overdue')}</div>
              <div className={cx('num mt-1 text-title-sm', q.data && q.data.totals.overdueOutstanding > 0 ? 'text-danger' : 'text-ink')}>
                {q.data ? formatVnd(q.data.totals.overdueOutstanding) : '—'}
              </div>
            </div>
          </div>
          <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
            <DataTable caption={t('col.receivable.title')} columns={columns} rows={q.data?.items ?? []} rowKey={(i) => i.id} loading={q.isPending}
              empty={t('col.receivable.empty')} onRowClick={(i) => navigate(`/app/transactions/${i.transactionId}`)}
              rowLabel={(i) => `${i.transactionNo ?? i.transactionId} – ${i.seqNo}. ${i.installmentName}`} />
            {q.data && q.data.total > 0 && (
              <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
            )}
          </div>
          {draft.isError && <div className="mt-3"><ErrorState error={draft.error} /></div>}
          <Dialog open={result !== null} title={t('aiDraft.reminderTitle', { name: result?.installmentName ?? '', no: result?.contractNo ?? result?.transactionNo ?? '' })}
            onClose={() => setResult(null)}>
            {result && (
              <div className="flex flex-col gap-3">
                <p className="text-sm text-ink-muted">
                  <span className="num">{formatVnd(result.amountOutstanding)} · {formatDate(result.dueDate)}</span> · {t('aiDraft.reminderHint')}
                </p>
                <AiDraftTextarea id="col-reminder-draft" value={text} onChange={setText} notices={result.notices} />
                <div className="flex flex-wrap justify-end gap-2">
                  <Button onClick={() => setResult(null)}>{t('aiDraft.close')}</Button>
                  <Button variant="primary" disabled={!text.trim()} onClick={() => {
                    void navigator.clipboard?.writeText(text).then(() => setCopied(true));
                  }}>{copied ? t('aiDraft.copied') : t('aiDraft.copy')}</Button>
                </div>
              </div>
            )}
          </Dialog>
        </>
      )}
    </>
  );
}
