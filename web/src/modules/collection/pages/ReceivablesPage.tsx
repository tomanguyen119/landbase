import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Checkbox, DataTable, Dialog, EmptyState, ErrorState, FilterBar, KeyFigures, Loading, MobileCardList, PageHeader, Pagination, Select, cx,
  type DataColumn,
} from '../../../design-system';
import { formatCompact } from '../../../design-system/charts/format';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { OverdueMark } from '../../../domain-ui/OverdueMark';
import { useTransactionParties } from '../../../domain-ui/transactionParties';
import { useCan } from '../../../platform/permissions/useCan';
import { AiDraftButton, AiDraftTextarea, useAiDraftAvailable } from '../../../domain-ui/AiDraft';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { OPEN_INSTALLMENT_STATUSES, useAiDraftReminder, useInstallments, type InstallmentAging, type ReminderDraft } from '../api';
import { ColStatus, dueState } from './shared';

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
  const parties = useTransactionParties();
  const party = (txId: number) => parties.data?.[txId];
  const narrow = useMediaQuery('(max-width: 767px)');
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
  // key figures: "374 tỷ ₫" on a phone, where the full amount would wrap; the exact amount from sm up and in the title
  const money = (v: number) => (
    <span title={formatVnd(v)}><span className="sm:hidden">{formatCompact(v, 'VND', true)}</span><span className="hidden sm:inline">{formatVnd(v)}</span></span>
  );
  const due = (i: InstallmentAging) => {
    const s = dueState(i);
    // one overdue signal per row: an overdue installment shows the calm mark "Quá hạn · N ngày" alone (no red pill plus "quá hạn N ngày")
    const overdue = s.status === 'OVERDUE';
    return { status: s.status, overdue, note: overdue ? null : s.note && t(`col.receivable.${s.note.key}`, { days: s.note.days }) };
  };
  const signal = (i: InstallmentAging) => due(i).overdue
    ? <OverdueMark show label={t('col.status.OVERDUE')} days={i.daysPastDue} />
    : <ColStatus status={due(i).status} t={t} />;
  // only open installments are listed, so "đã thu" is mostly empty: the column shows only when a row on this page has a part payment
  const anyPaid = !!q.data?.items.some((i) => i.amountPaid > 0);
  const anyParty = !!q.data?.items.some((i) => party(i.transactionId)?.customerName);
  const columns: DataColumn<InstallmentAging>[] = [
    ...(anyParty ? [{ key: 'customer', header: t('col.receivable.customer'), cell: (i: InstallmentAging) => (party(i.transactionId)?.customerName ? (
      <>
        <div className="font-medium text-ink">{party(i.transactionId)?.customerName}</div>
        <div className="num text-caption text-ink-muted">{party(i.transactionId)?.propertyCode}</div>
      </>
    ) : <span className="text-ink-subtle">—</span>) }] : []),
    { key: 'transaction', header: t('col.receipt.transaction'), cell: (i) => (
      <>
        <Link className="num text-link underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.transactionNo ?? i.transactionId}</Link>
        <div className="num text-caption text-ink-muted">{i.scheduleNo}</div>
      </>
    ) },
    { key: 'name', header: t('col.installment.name'), cell: (i) => `${i.seqNo}. ${i.installmentName}` },
    { key: 'dueDate', header: t('col.installment.dueDate'), numeric: true, cell: (i) => (
      <>
        {i.dueDate ? formatDate(i.dueDate) : '—'}
        {due(i).note && <div className="num text-caption text-ink-muted">{due(i).note}</div>}
      </>
    ) },
    { key: 'due', header: t('col.installment.due'), numeric: true, cell: (i) => formatVnd(i.amountDue) },
    ...(anyPaid ? [{ key: 'paid', header: t('col.installment.paid'), numeric: true, cell: (i: InstallmentAging) => (
      i.amountPaid > 0 ? formatVnd(i.amountPaid) : <span className="text-ink-subtle">—</span>
    ) }] : []),
    { key: 'outstanding', header: t('col.installment.outstanding'), numeric: true, cell: (i) => <span className="font-medium text-ink">{formatVnd(i.outstanding)}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: (i) => signal(i) },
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
          <KeyFigures items={[
            { label: t('col.receivable.outstanding'), value: q.data ? money(q.data.totals.outstanding) : '—', emphasis: true },
            { label: t('col.receivable.overdue'), value: q.data
              ? <span className={cx(q.data.totals.overdueOutstanding > 0 && 'text-danger-fg')}>{money(q.data.totals.overdueOutstanding)}</span> : '—' },
            { label: t('col.receivable.count'), value: q.data ? formatNumber(q.data.totals.count) : '—' },
          ]} />
          <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
            {narrow ? (
              q.isPending ? <Loading /> : (q.data?.items.length ?? 0) === 0 ? <EmptyState size="sm">{t('col.receivable.empty')}</EmptyState> : (
                <MobileCardList items={(q.data?.items ?? []).map((i) => ({
                  key: i.id,
                  title: <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.seqNo}. {i.installmentName}</Link>,
                  subtitle: [party(i.transactionId)?.customerName, i.transactionNo ?? i.transactionId, i.dueDate ? formatDate(i.dueDate) : '—'].filter(Boolean).join(' · '),
                  trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(i.outstanding)}</span>{signal(i)}</span>,
                  detail: (due(i).note || (canDraft && i.dueDate)) ? (
                    <span className="flex items-center justify-between gap-2">
                      <span className="text-caption text-ink-muted">{due(i).note ?? ''}</span>
                      {canDraft && i.dueDate && <AiDraftButton label={t('aiDraft.reminder')} loading={draft.isPending && draft.variables === i.id} onClick={() => ask(i.id)} />}
                    </span>
                  ) : undefined,
                }))} />
              )
            ) : <DataTable caption={t('col.receivable.title')} columns={columns} rows={q.data?.items ?? []} rowKey={(i) => i.id} loading={q.isPending}
              empty={t('col.receivable.empty')} onRowClick={(i) => navigate(`/app/transactions/${i.transactionId}`)}
              rowLabel={(i) => `${i.transactionNo ?? i.transactionId} – ${i.seqNo}. ${i.installmentName}`} />}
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
