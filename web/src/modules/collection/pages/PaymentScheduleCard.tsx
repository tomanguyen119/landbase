import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { GenerateDocumentButton } from '../../../domain-ui/GeneratedDocuments';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useReceipts, useSchedules } from '../api';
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
  return (
    <Card className="mt-4" title={t('col.schedule.title')}
      actions={isActive && canCreate && current && <Button variant="primary" onClick={() => setDialog(true)}>{t('col.receipt.create')}</Button>}>
      {canSchedule && (schedules.isPending ? <Loading /> : schedules.isError ? <ErrorState error={schedules.error} /> : schedules.data.length === 0 ? (
        <EmptyState>{t('col.schedule.empty')}</EmptyState>
      ) : (
        schedules.data.map((s) => (
          <div key={s.id} className="mb-3">
            <p className="mb-1 flex flex-wrap items-center gap-2 text-sm">
              <span className="font-mono">{s.scheduleNo}</span>{t(`col.kind.${s.scheduleKind}`)} · {formatVnd(s.totalPaid)} / {formatVnd(s.totalAmount)}
              <ColStatus status={s.status} t={t} />
              {s.closeReason && <span className="text-xs text-ink-muted">{s.closeReason}</span>}
              <AiAskButtons compact entity={{ type: 'col.PaymentSchedule', id: s.id, label: s.scheduleNo }} />
            </p>
            <table className="w-full text-sm">
              <thead className="text-left text-ink-muted">
                <tr>
                  <th className="px-3 py-1 font-medium">{t('col.installment.name')}</th>
                  <th className="px-3 py-1 font-medium">{t('col.installment.dueDate')}</th>
                  <th className="px-3 py-1 text-right font-medium">{t('col.installment.due')}</th>
                  <th className="px-3 py-1 text-right font-medium">{t('col.installment.paid')}</th>
                  <th className="px-3 py-1 text-right font-medium">{t('col.installment.outstanding')}</th>
                  <th className="px-3 py-1 font-medium">{t('col.statusLabel')}</th>
                  <th className="px-3 py-1" />
                </tr>
              </thead>
              <tbody>
                {s.installments.map((i) => (
                  <tr key={i.id} className="border-t border-line">
                    <td className="px-3 py-1">{i.seqNo}. {i.installmentName}</td>
                    <td className="px-3 py-1">{i.dueDate ? formatDate(i.dueDate) : '—'}</td>
                    <td className="px-3 py-1 text-right">{formatVnd(i.amountDue)}</td>
                    <td className="px-3 py-1 text-right">{formatVnd(i.amountPaid)}</td>
                    <td className="px-3 py-1 text-right">{formatVnd(i.outstanding)}</td>
                    <td className="px-3 py-1"><ColStatus status={i.status} t={t} /></td>
                    <td className="px-3 py-1 text-right">
                      {s.status === 'ACTIVE' && i.outstanding > 0 && <GenerateDocumentButton documentType="PAYMENT_NOTICE" recordId={i.id} />}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ))
      ))}
      {canReceipts && (receipts.isPending ? <Loading /> : receipts.isError ? <ErrorState error={receipts.error} /> : receipts.data.items.length > 0 && (
        <>
          <h3 className="mb-1 mt-3 text-sm font-semibold">{t('col.receipt.list')}</h3>
          <ReceiptTable items={receipts.data.items} showTransaction={false} />
        </>
      ))}
      {dialog && <ReceiptDialog transactionId={transactionId} onClose={() => setDialog(false)} />}
    </Card>
  );
}
