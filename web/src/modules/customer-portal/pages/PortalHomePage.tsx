import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { outstandingByDeal, useMyDeals, useMyHandovers, useMyInstallments, useMyPaymentTerms, useMyPenaltyNotices, useMyReceipts } from '../api';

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
  return (
    <>
      <PageHeader title={t('portal.home')} />
      <div className="grid gap-4">
        <Card title={t('portal.deals')}>
          {deals.data.length === 0 ? <EmptyState>{t('portal.noDeals')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={deals.data.map((d) => ({
              key: d.id, title: d.propertyCode ?? `#${d.propertyId}`,
              subtitle: `${d.transactionNo} · ${t(`portal.roleValue.${d.partyRole}`, { defaultValue: d.partyRole })}${d.ownershipPct != null ? ` (${d.ownershipPct}%)` : ''}`,
              trailing: <span className="flex flex-col items-end gap-0.5"><span className="font-medium text-ink tabular-nums">{formatVnd(owed.get(d.id) ?? 0)}</span><span className="text-xs text-ink-muted">{t('portal.owed')}</span></span>,
              detail: t(`sal.status.${d.status}`, { defaultValue: d.status }),
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('portal.unit')}</th><th>{t('portal.dealNo')}</th><th>{t('portal.role')}</th><th>{t('col.statusLabel')}</th><th className="text-right">{t('portal.owed')}</th>
              </tr></thead>
              <tbody>
                {deals.data.map((d) => (
                  <tr key={d.id} className="border-t border-line">
                    <td className="font-medium">{d.propertyCode ?? `#${d.propertyId}`}</td>
                    <td className="font-mono">{d.transactionNo}</td>
                    <td>{t(`portal.roleValue.${d.partyRole}`, { defaultValue: d.partyRole })}{d.ownershipPct != null && ` (${d.ownershipPct}%)`}</td>
                    <td>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</td>
                    <td className="text-right">{formatVnd(owed.get(d.id) ?? 0)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
        </Card>

        <Card title={t('portal.schedule')}>
          {inst.isError ? <ErrorState error={inst.error} /> : !inst.data?.length ? <EmptyState>{t('col.schedule.empty')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={inst.data.map((i) => ({
              key: i.id, title: i.installmentName,
              subtitle: `${i.transactionNo} · ${i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate))}`,
              trailing: <span className="font-medium text-ink tabular-nums">{formatVnd(i.outstanding)}</span>,
              detail: `${t(`col.status.${i.status}`, { defaultValue: i.status })} · ${formatVnd(i.amountPaid)} / ${formatVnd(i.amountDue)}`,
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('portal.dealNo')}</th><th>{t('col.installment.name')}</th><th>{t('col.installment.dueDate')}</th>
                <th className="text-right">{t('col.installment.due')}</th><th className="text-right">{t('col.installment.paid')}</th>
                <th className="text-right">{t('col.installment.outstanding')}</th><th>{t('col.statusLabel')}</th>
              </tr></thead>
              <tbody>
                {inst.data.map((i) => (
                  <tr key={i.id} className="border-t border-line">
                    <td className="font-mono">{i.transactionNo}</td><td>{i.installmentName}</td><td>{i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate))}</td>
                    <td className="text-right">{formatVnd(i.amountDue)}</td><td className="text-right">{formatVnd(i.amountPaid)}</td>
                    <td className="text-right font-medium">{formatVnd(i.outstanding)}</td>
                    <td>{t(`col.status.${i.status}`, { defaultValue: i.status })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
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

        <Card title={t('portal.receipts')}>
          <p className="mb-2 text-xs text-ink-muted">{t('portal.receiptsHint')}</p>
          {receipts.isError ? <ErrorState error={receipts.error} /> : !receipts.data?.length ? <EmptyState>{t('portal.noReceipts')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={receipts.data.map((r) => ({
              key: r.id, title: r.receiptNo,
              subtitle: [formatDate(r.receivedDate), t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel }), r.transactionNo].filter(Boolean).join(' · '),
              trailing: <span className="font-medium text-ink tabular-nums">{formatVnd(r.amount)}</span>,
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('col.receipt.no')}</th><th>{t('col.receipt.receivedDate')}</th><th>{t('col.receipt.channel')}</th><th>{t('portal.dealNo')}</th>
                <th className="text-right">{t('col.receipt.amount')}</th>
              </tr></thead>
              <tbody>
                {receipts.data.map((r) => (
                  <tr key={r.id} className="border-t border-line">
                    <td className="font-mono">{r.receiptNo}</td><td>{formatDate(r.receivedDate)}</td>
                    <td>{t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel })}</td><td className="font-mono">{r.transactionNo ?? '–'}</td>
                    <td className="text-right">{formatVnd(r.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
        </Card>

        {!!penalties.data?.length && (
          <Card title={t('latePenalty.portalTitle')}>
            <p className="mb-2 text-xs text-ink-muted">{t('latePenalty.portalHint')}</p>
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('latePenalty.noticeNo')}</th><th>{t('portal.dealNo')}</th><th>{t('latePenalty.periodTo')}</th><th className="text-right">{t('latePenalty.amount')}</th>
              </tr></thead>
              <tbody>
                {penalties.data.map((n) => (
                  <tr key={n.id} className="border-t border-line">
                    <td className="font-mono">{n.noticeNo}</td><td className="font-mono">{n.transactionNo ?? '–'}</td><td>{formatDate(n.periodTo)}</td>
                    <td className="text-right">{formatVnd(n.totalAmount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Card>
        )}

        <Card title={t('portal.handovers')}>
          {handovers.isError ? <ErrorState error={handovers.error} /> : !handovers.data?.length ? <EmptyState>{t('portal.noHandovers')}</EmptyState> : (
            <ul className="grid gap-2 text-sm">
              {handovers.data.map((h) => (
                <li key={h.id} className="rounded-md border border-line p-3">
                  <div className="font-medium">{h.propertyCode ?? `#${h.propertyId}`} · {t(`hdo.status.${h.status}`, { defaultValue: h.status })}</div>
                  {h.appointmentAt && <div>{t('portal.appointment')}: {formatDateTime(h.appointmentAt)}{h.appointmentLocation && ` – ${h.appointmentLocation}`}</div>}
                  {h.actualHandoverAt && <div>{t('portal.handedOverAt')}: {formatDateTime(h.actualHandoverAt)}</div>}
                  {h.openDefects > 0 && <div className="text-warning">{t('portal.openDefects', { count: h.openDefects })}</div>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
    </>
  );
}
