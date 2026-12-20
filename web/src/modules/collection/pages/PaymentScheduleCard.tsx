import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, EmptyState, ErrorState, Loading, type DataColumn } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { GenerateDocumentButton } from '../../../domain-ui/GeneratedDocuments';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type Installment, type Schedule, useReceipts, useSchedules } from '../api';
import { ColStatus, ReceiptDialog, ReceiptTable } from './shared';

/**
 * Payment schedule and receipts of a transaction (ADR-019). Amounts paid come only from confirmed receipts allocated by the server; nothing here
 * types an amount paid.
 */
export function PaymentScheduleCard({ transactionId, isActive }: { transactionId: number; isActive: boolean }) {
  const { t } = useTranslation();
  const canSchedule = useCan('col.schedule.view');
  const canReceipts = useCan('pay.receipt.view');
  const canCreate = useCan('pay.receipt.create');
  const schedules = useSchedules(transactionId, canSchedule);
  const receipts = useReceipts({ transactionId, pageSize: 50 }, canReceipts);
  const [dialog, setDialog] = useState(false);
  if (!canSchedule && !canReceipts) return null;
  const current = schedules.data?.find((s) => s.isCurrent && s.status === 'ACTIVE');
  const columns = (s: Schedule): DataColumn<Installment>[] => [
    { key: 'name', header: t('col.installment.name'), cell: (i) => `${i.seqNo}. ${i.installmentName}` },
    { key: 'dueDate', header: t('col.installment.dueDate'), numeric: true, cell: (i) => (i.dueDate ? formatDate(i.dueDate) : '—') },
    { key: 'due', header: t('col.installment.due'), numeric: true, cell: (i) => formatVnd(i.amountDue) },
    { key: 'paid', header: t('col.installment.paid'), numeric: true, cell: (i) => formatVnd(i.amountPaid) },
    { key: 'outstanding', header: t('col.installment.outstanding'), numeric: true, cell: (i) => formatVnd(i.outstanding) },
    { key: 'status', header: t('col.statusLabel'), cell: (i) => <ColStatus status={i.status} t={t} /> },
    { key: 'doc', header: <span className="sr-only">{t('col.actions')}</span>, align: 'right',
      cell: (i) => s.status === 'ACTIVE' && i.outstanding > 0 && <GenerateDocumentButton documentType="PAYMENT_NOTICE" recordId={i.id} /> },
  ];
  return (
    <Card className="mt-4" title={t('col.schedule.title')}
      actions={isActive && canCreate && current && <Button size="sm" variant="primary" onClick={() => setDialog(true)}>{t('col.receipt.create')}</Button>}>
      {canSchedule && (schedules.isPending ? <Loading /> : schedules.isError ? <ErrorState error={schedules.error} /> : schedules.data.length === 0 ? (
        <EmptyState>{t('col.schedule.empty')}</EmptyState>
      ) : (
        schedules.data.map((s) => (
          <div key={s.id} className="mb-4">
            <p className="mb-2 flex flex-wrap items-center gap-2 text-sm">
              <span className="num font-medium text-ink">{s.scheduleNo}</span>{t(`col.kind.${s.scheduleKind}`)} ·
              <span className="num">{formatVnd(s.totalPaid)} / {formatVnd(s.totalAmount)}</span>
              <ColStatus status={s.status} t={t} />
              {s.closeReason && <span className="text-caption text-ink-muted">{s.closeReason}</span>}
              <AiAskButtons compact entity={{ type: 'col.PaymentSchedule', id: s.id, label: s.scheduleNo }} />
            </p>
            <div className="overflow-hidden rounded-md border border-line">
              <DataTable caption={`${t('col.schedule.title')} ${s.scheduleNo}`} columns={columns(s)} rows={s.installments} rowKey={(i) => i.id} density="compact" />
            </div>
          </div>
        ))
      ))}
      {canReceipts && (receipts.isPending ? <Loading /> : receipts.isError ? <ErrorState error={receipts.error} /> : receipts.data.items.length > 0 && (
        <>
          <h3 className="mb-2 mt-4 text-sm font-semibold text-ink">{t('col.receipt.list')}</h3>
          <div className="overflow-hidden rounded-md border border-line"><ReceiptTable items={receipts.data.items} showTransaction={false} /></div>
        </>
      ))}
      {dialog && <ReceiptDialog transactionId={transactionId} onClose={() => setDialog(false)} />}
    </Card>
  );
}
