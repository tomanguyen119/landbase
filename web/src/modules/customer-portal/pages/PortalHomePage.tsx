import { useTranslation } from 'react-i18next';
import { CalendarClock, KeyRound } from 'lucide-react';
import { Badge, Card, DataTable, EmptyState, ErrorState, Loading, PageHeader, type DataColumn } from '../../../design-system';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import {
  outstandingByDeal, type PortalDeal, type PortalInstallment, type PortalPenaltyNotice, type PortalReceipt, useMyDeals, useMyHandovers, useMyInstallments, useMyPaymentTerms, useMyPenaltyNotices, useMyReceipts,
} from '../api';

/** Customer portal home (ADR-043): my units and deals, what is due, the money the developer confirmed, handover appointments. Read only. */
export function PortalHomePage() {
  const { t } = useTranslation();
  const deals = useMyDeals();
  const inst = useMyInstallments();
  const receipts = useMyReceipts();
  const handovers = useMyHandovers();
  const penalties = useMyPenaltyNotices();
  const terms = useMyPaymentTerms();
  if (deals.isPending) return <Loading />;
  if (deals.isError) return <ErrorState error={deals.error} onRetry={() => void deals.refetch()} />;
  const owed = outstandingByDeal(inst.data ?? []);
  const money = (v: number) => formatVnd(v);
  const dealCols: DataColumn<PortalDeal>[] = [
    { key: 'unit', header: t('portal.unit'), cell: (d) => <span className="font-medium">{d.propertyCode ?? `#${d.propertyId}`}</span> },
    { key: 'no', header: t('portal.dealNo'), cell: (d) => <span className="font-mono">{d.transactionNo}</span> },
    { key: 'role', header: t('portal.role'), value: (d) => `${t(`portal.roleValue.${d.partyRole}`, { defaultValue: d.partyRole })}${d.ownershipPct != null ? ` (${d.ownershipPct}%)` : ''}` },
    { key: 'status', header: t('col.statusLabel'), value: (d) => t(`sal.status.${d.status}`, { defaultValue: d.status }) },
    { key: 'owed', header: t('portal.owed'), numeric: true, cell: (d) => money(owed.get(d.id) ?? 0) },
  ];
  const instCols: DataColumn<PortalInstallment>[] = [
    { key: 'no', header: t('portal.dealNo'), cell: (i) => <span className="font-mono">{i.transactionNo}</span> },
    { key: 'name', header: t('col.installment.name'), value: (i) => i.installmentName, className: 'min-w-[10rem]' },
    { key: 'due', header: t('col.installment.dueDate'), cell: (i) => <span className="num">{i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate))}</span> },
    { key: 'amountDue', header: t('col.installment.due'), numeric: true, cell: (i) => money(i.amountDue) },
    { key: 'paid', header: t('col.installment.paid'), numeric: true, cell: (i) => money(i.amountPaid) },
    { key: 'outstanding', header: t('col.installment.outstanding'), numeric: true, cell: (i) => <span className="font-medium">{money(i.outstanding)}</span> },
    { key: 'status', header: t('col.statusLabel'), value: (i) => t(`col.status.${i.status}`, { defaultValue: i.status }) },
  ];
  const receiptCols: DataColumn<PortalReceipt>[] = [
    { key: 'no', header: t('col.receipt.no'), cell: (r) => <span className="font-mono">{r.receiptNo}</span> },
    { key: 'date', header: t('col.receipt.receivedDate'), cell: (r) => <span className="num">{formatDate(r.receivedDate)}</span> },
    { key: 'channel', header: t('col.receipt.channel'), value: (r) => t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel }) },
    { key: 'deal', header: t('portal.dealNo'), cell: (r) => <span className="font-mono">{r.transactionNo ?? '–'}</span> },
    { key: 'amount', header: t('col.receipt.amount'), numeric: true, cell: (r) => money(r.amount) },
  ];
  const penaltyCols: DataColumn<PortalPenaltyNotice>[] = [
    { key: 'no', header: t('latePenalty.noticeNo'), cell: (n) => <span className="font-mono">{n.noticeNo}</span> },
    { key: 'deal', header: t('portal.dealNo'), cell: (n) => <span className="font-mono">{n.transactionNo ?? '–'}</span> },
    { key: 'to', header: t('latePenalty.periodTo'), cell: (n) => <span className="num">{formatDate(n.periodTo)}</span> },
    { key: 'amount', header: t('latePenalty.amount'), numeric: true, cell: (n) => money(n.totalAmount) },
  ];
  return (
    <>
      <PageHeader title={t('portal.home')} />
      <div className="grid gap-4">
        <Card title={t('portal.deals')} padding="none">
          {deals.data.length === 0 ? <EmptyState size="sm">{t('portal.noDeals')}</EmptyState>
            : <DataTable caption={t('portal.deals')} columns={dealCols} rows={deals.data} rowKey={(d) => d.id} />}
        </Card>

        <Card title={t('portal.schedule')} padding="none">
          {inst.isError ? <div className="p-4"><ErrorState error={inst.error} /></div> : !inst.data?.length ? <EmptyState size="sm">{t('col.schedule.empty')}</EmptyState>
            : <DataTable caption={t('portal.schedule')} columns={instCols} rows={inst.data} rowKey={(i) => i.id} />}
        </Card>

        {!!terms.data?.length && (
          <Card title={t('plan.portalTitle')}>
            <ul className="flex flex-col gap-3">
              {terms.data.map((x) => (
                <li key={x.transactionId}>
                  <div className="font-mono text-sm">{x.transactionNo}</div>
                  <PaymentMethodSummary methodName={x.paymentMethodName} penalty={x.penalty} />
                </li>
              ))}
            </ul>
          </Card>
        )}

        <Card title={t('portal.receipts')} description={t('portal.receiptsHint')} padding="none">
          {receipts.isError ? <div className="p-4"><ErrorState error={receipts.error} /></div> : !receipts.data?.length ? <EmptyState size="sm">{t('portal.noReceipts')}</EmptyState>
            : <DataTable caption={t('portal.receipts')} columns={receiptCols} rows={receipts.data} rowKey={(r) => r.id} />}
        </Card>

        {!!penalties.data?.length && (
          <Card title={t('latePenalty.portalTitle')} description={t('latePenalty.portalHint')} padding="none">
            <DataTable caption={t('latePenalty.portalTitle')} columns={penaltyCols} rows={penalties.data} rowKey={(n) => n.id} />
          </Card>
        )}

        <Card title={t('portal.handovers')}>
          {handovers.isError ? <ErrorState error={handovers.error} /> : !handovers.data?.length ? <EmptyState size="sm" icon={<KeyRound />}>{t('portal.noHandovers')}</EmptyState> : (
            <ul className="grid gap-2 text-sm sm:grid-cols-2">
              {handovers.data.map((h) => (
                <li key={h.id} className="flex flex-col gap-1.5 rounded-lg border border-line bg-surface p-3">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="text-body font-semibold">{h.propertyCode ?? `#${h.propertyId}`}</span>
                    <Badge tone={h.actualHandoverAt ? 'success' : 'info'}>{t(`hdo.status.${h.status}`, { defaultValue: h.status })}</Badge>
                  </div>
                  {h.appointmentAt && (
                    <div className="flex items-start gap-1.5"><CalendarClock className="mt-0.5 h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
                      <span>{t('portal.appointment')}: <span className="num">{formatDateTime(h.appointmentAt)}</span>{h.appointmentLocation && ` – ${h.appointmentLocation}`}</span></div>
                  )}
                  {h.actualHandoverAt && <div>{t('portal.handedOverAt')}: <span className="num">{formatDateTime(h.actualHandoverAt)}</span></div>}
                  {h.openDefects > 0 && <div><Badge tone="warning">{t('portal.openDefects', { count: h.openDefects })}</Badge></div>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
    </>
  );
}
