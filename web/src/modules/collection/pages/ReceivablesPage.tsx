import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Dialog, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader, cx } from '../../../design-system';
import { formatCompact } from '../../../design-system/charts';
import { OverdueMark } from '../../../domain-ui/OverdueMark';
import { useTransactionParties } from '../../../domain-ui/transactionParties';
import { useCan } from '../../../platform/permissions/useCan';
import { AiDraftButton, AiDraftTextarea, useAiDraftAvailable } from '../../../domain-ui/AiDraft';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { OPEN_INSTALLMENT_STATUSES, useAiDraftReminder, useInstallments, type ReminderDraft } from '../api';
import { ColStatus, dueState, inputCls } from './shared';

/**
 * Receivables by installment (ADR-021): open installments of current schedules in the user's projects, oldest due first, with days past due.
 * Read only – late interest is not computed (BQ-18). "Soạn tin nhắc nợ" (ADR-072) asks AI for a reminder text to copy; nothing is sent.
 */
export function ReceivablesPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [overdueOnly, setOverdueOnly] = useState(false);
  const [page, setPage] = useState(1);
  const q = useInstallments({ status: status || undefined, overdueOnly: overdueOnly || undefined, page, pageSize: 50 });
  const parties = useTransactionParties();
  const party = (txId: number) => parties.data?.[txId];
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
  // key figures: "374 tỷ ₫" on a phone, where the full amount would wrap, the exact amount from sm up and in the title
  const money = (v: number) => (
    <span title={formatVnd(v)}><span className="sm:hidden">{formatCompact(v, 'VND', true)}</span><span className="hidden sm:inline">{formatVnd(v)}</span></span>
  );
  // only open installments are listed, so "đã thu" is mostly empty: the column shows only when a row on this page has a part payment
  const due = (i: { status: string; dueDate: string | null; daysPastDue: number }) => {
    const s = dueState(i);
    // one overdue signal per row: an overdue installment shows the calm mark "Quá hạn · N ngày" alone (no red pill plus "quá hạn N ngày")
    const overdue = s.status === 'OVERDUE';
    return { status: s.status, overdue, note: overdue ? null : s.note && t(`col.receivable.${s.note.key}`, { days: s.note.days }) };
  };
  const signal = (i: { status: string; dueDate: string | null; daysPastDue: number }) => due(i).overdue
    ? <OverdueMark show label={t('col.status.OVERDUE')} days={i.daysPastDue} />
    : <ColStatus status={due(i).status} t={t} />;
  const anyPaid = !!q.data?.items.some((i) => i.amountPaid > 0);
  return (
    <>
      <PageHeader title={t('col.receivable.title')} />
      <p className="mb-3 text-sm text-ink-muted">{t('col.receivable.hint')}</p>
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <select aria-label={t('col.statusLabel')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('col.all')}</option>
          {OPEN_INSTALLMENT_STATUSES.map((s) => <option key={s} value={s}>{t(`col.status.${s}`)}</option>)}
        </select>
        <label className="flex cursor-pointer items-center gap-2">
          <input type="checkbox" checked={overdueOnly} onChange={(e) => { setOverdueOnly(e.target.checked); setPage(1); }} />
          {t('col.receivable.overdueOnly')}
        </label>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <>
          <KeyFigures items={[
            { label: t('col.receivable.outstanding'), value: money(q.data.totals.outstanding), emphasis: true },
            { label: t('col.receivable.overdue'), value: <span className={cx(q.data.totals.overdueOutstanding > 0 && 'text-danger-fg')}>{money(q.data.totals.overdueOutstanding)}</span> },
            { label: t('col.receivable.count'), value: formatNumber(q.data.totals.count) },
          ]} />
          {q.data.items.length === 0 ? <EmptyState>{t('col.receivable.empty')}</EmptyState> : (
            <div className="lb-table-wrap">
              <MobileCardList items={q.data.items.map((i) => ({
                key: i.id,
                title: <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.seqNo}. {i.installmentName}</Link>,
                subtitle: [party(i.transactionId)?.customerName, i.transactionNo ?? i.transactionId, i.dueDate ? formatDate(i.dueDate) : '—'].filter(Boolean).join(' · '),
                trailing: <span className="flex flex-col items-end gap-1"><span className="font-medium text-ink tabular-nums">{formatVnd(i.outstanding)}</span>{signal(i)}</span>,
                detail: (due(i).note || (canDraft && i.dueDate)) ? (
                  <span className="flex items-center justify-between gap-2">
                    <span className="text-xs text-ink-muted">{due(i).note ?? ''}</span>
                    {canDraft && i.dueDate && <AiDraftButton label={t('aiDraft.reminder')} loading={draft.isPending && draft.variables === i.id} onClick={() => ask(i.id)} />}
                  </span>
                ) : undefined,
              }))} />
              <table className="hidden w-full text-sm md:table">
                <thead className="bg-surface-2 text-left text-ink-muted">
                  <tr>
                    <th className="px-3 py-2 font-medium">{t('col.receivable.customer')}</th>
                    <th className="px-3 py-2 font-medium">{t('col.receipt.transaction')}</th>
                    <th className="px-3 py-2 font-medium">{t('col.installment.name')}</th>
                    <th className="px-3 py-2 font-medium">{t('col.installment.dueDate')}</th>
                    <th className="px-3 py-2 text-right font-medium">{t('col.installment.due')}</th>
                    {anyPaid && <th className="px-3 py-2 text-right font-medium">{t('col.installment.paid')}</th>}
                    <th className="px-3 py-2 text-right font-medium">{t('col.installment.outstanding')}</th>
                    <th className="px-3 py-2 font-medium">{t('col.statusLabel')}</th>
                    {canDraft && <th className="px-3 py-2"><span className="sr-only">{t('aiDraft.reminder')}</span></th>}
                  </tr>
                </thead>
                <tbody>
                  {q.data.items.map((i) => (
                    <tr key={i.id} className="border-t border-line">
                      <td className="px-3 py-2">
                        {party(i.transactionId)?.customerName ? (
                          <><div className="font-medium text-ink">{party(i.transactionId)?.customerName}</div>
                            <div className="text-xs text-ink-muted tabular-nums">{party(i.transactionId)?.propertyCode}</div></>
                        ) : <span className="text-ink-subtle">—</span>}
                      </td>
                      <td className="px-3 py-2">
                        <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${i.transactionId}`}>{i.transactionNo ?? i.transactionId}</Link>
                        <div className="font-mono text-xs text-ink-muted">{i.scheduleNo}</div>
                      </td>
                      <td className="px-3 py-2">{i.seqNo}. {i.installmentName}</td>
                      <td className="px-3 py-2">
                        {i.dueDate ? formatDate(i.dueDate) : '—'}
                        {due(i).note && <div className="text-xs text-ink-muted tabular-nums">{due(i).note}</div>}
                      </td>
                      <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{formatVnd(i.amountDue)}</td>
                      {anyPaid && <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{i.amountPaid > 0 ? formatVnd(i.amountPaid) : <span className="text-ink-subtle">—</span>}</td>}
                      <td className="whitespace-nowrap px-3 py-2 text-right font-medium tabular-nums">{formatVnd(i.outstanding)}</td>
                      <td className="px-3 py-2">{signal(i)}</td>
                      {canDraft && (
                        <td className="px-3 py-2">
                          {i.dueDate && <AiDraftButton label={t('aiDraft.reminder')} loading={draft.isPending && draft.variables === i.id} onClick={() => ask(i.id)} />}
                        </td>
                      )}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {draft.isError && <div className="mt-3"><ErrorState error={draft.error} /></div>}
          <Dialog open={result !== null} title={t('aiDraft.reminderTitle', { name: result?.installmentName ?? '', no: result?.contractNo ?? result?.transactionNo ?? '' })}
            onClose={() => setResult(null)}>
            {result && (
              <div className="flex flex-col gap-3">
                <p className="text-sm text-ink-muted">
                  {formatVnd(result.amountOutstanding)} · {formatDate(result.dueDate)} · {t('aiDraft.reminderHint')}
                </p>
                <AiDraftTextarea id="col-reminder-draft" value={text} onChange={setText} notices={result.notices} />
                <div className="flex justify-end gap-2">
                  <Button onClick={() => setResult(null)}>{t('aiDraft.close')}</Button>
                  <Button variant="primary" disabled={!text.trim()} onClick={() => {
                    void navigator.clipboard?.writeText(text).then(() => setCopied(true));
                  }}>{copied ? t('aiDraft.copied') : t('aiDraft.copy')}</Button>
                </div>
              </div>
            )}
          </Dialog>
          <div className="mt-3 flex items-center justify-between text-sm text-ink-muted">
            <span>{t('col.total', { value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((p) => p + 1)}>›</Button>
            </span>
          </div>
        </>
      )}
    </>
  );
}
