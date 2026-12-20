import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatCompact } from '../../../design-system/charts';
import { InstallmentPill, SalesStagePill, TonePill } from '../../../domain-ui/StatusPills';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { nextDue, outstandingByDeal, useMyDeals, useMyHandovers, useMyInstallments, useMyPaymentTerms, useMyPenaltyNotices, useMyReceipts } from '../api';

const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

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
  const items = inst.data ?? [];
  const totalOwed = items.reduce((a, i) => a + i.outstanding, 0);
  const totalPaid = items.reduce((a, i) => a + i.amountPaid, 0);
  const totalDue = items.reduce((a, i) => a + i.amountDue, 0);
  const next = nextDue(items, today());
  const role = (d: (typeof deals.data)[number]) => t(`portal.roleValue.${d.partyRole}`, { defaultValue: d.partyRole })
    + (d.ownershipPct != null && d.ownershipPct < 100 ? ` · ${t('portal.ownership', { pct: d.ownershipPct })}` : '');
  const dueText = (days: number) => (days > 0 ? t('portal.dueIn', { count: days }) : days === 0 ? t('portal.dueToday') : t('portal.overdueBy', { count: -days }));
  const owedCell = (id: number) => (!owed.has(id) ? t('portal.noSchedule') : (owed.get(id) ?? 0) > 0 ? formatVnd(owed.get(id) ?? 0) : t('portal.paidUp'));
  // the role column only earns its place when the roles differ (co-owners, shares); a list of "Người mua" says nothing
  const showRole = new Set(deals.data.map(role)).size > 1;
  // KPI money reads "12,21 tỷ ₫"; the exact amount is on hover and, for what is owed, on the line below
  const money = (v: number) => <span title={formatVnd(v)}>{formatCompact(v, 'VND', true)}</span>;
  return (
    <>
      <PageHeader title={t('portal.home')} />
      {inst.data && (
        <KeyFigures items={[
          { label: t('portal.kpiOwed'), value: money(totalOwed), emphasis: true, hint: <span className="tabular-nums">{formatVnd(totalOwed)}</span> },
          { label: t('portal.kpiPaid'), value: money(totalPaid),
            hint: totalDue > 0 ? t('portal.kpiPaidHint', { pct: `${((totalPaid / totalDue) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %` }) : undefined },
          next ? { label: t('portal.kpiNext'), value: money(next.item.outstanding),
            hint: <span title={`${next.item.installmentName} · ${formatDate(next.item.dueDate)}`}><span className={next.days < 0 ? 'font-medium text-danger-fg' : 'font-medium text-ink-muted'}>{dueText(next.days)}</span> · {formatDate(next.item.dueDate)}</span> }
            : { label: t('portal.kpiNext'), value: '—', hint: t('portal.kpiNone') },
          { label: t('portal.kpiUnits'), value: String(new Set(deals.data.map((d) => d.propertyId)).size),
            hint: t('portal.kpiUnitsHint', { count: deals.data.filter((d) => d.isActive).length }) },
        ]} />
      )}
      <div className="grid gap-4">
        <Card title={t('portal.deals')}>
          {deals.data.length === 0 ? <EmptyState>{t('portal.noDeals')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={deals.data.map((d) => ({
              key: d.id, title: d.propertyCode ?? `#${d.propertyId}`,
              subtitle: showRole ? `${d.transactionNo} · ${role(d)}` : d.transactionNo,
              trailing: <SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill>,
              detail: `${t('portal.owed')}: ${owedCell(d.id)}`,
            }))} />
            <div className="hidden overflow-x-auto md:block"><table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('portal.unit')}</th><th>{t('portal.dealNo')}</th>{showRole && <th>{t('portal.role')}</th>}<th>{t('col.statusLabel')}</th><th className="text-right">{t('portal.owed')}</th>
              </tr></thead>
              <tbody>
                {deals.data.map((d) => (
                  <tr key={d.id} className="border-t border-line">
                    <td className="font-medium">{d.propertyCode ?? `#${d.propertyId}`}</td>
                    <td className="font-mono">{d.transactionNo}</td>
                    {showRole && <td className="whitespace-nowrap">{role(d)}</td>}
                    <td><SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill></td>
                    <td className={owed.get(d.id) ? 'whitespace-nowrap text-right font-medium tabular-nums' : 'whitespace-nowrap text-right text-ink-subtle tabular-nums'}>{owedCell(d.id)}</td>
                  </tr>
                ))}
              </tbody>
            </table></div>
            </>
          )}
        </Card>

        <Card title={t('portal.schedule')}>
          {inst.isError ? <ErrorState error={inst.error} /> : !inst.data?.length ? <EmptyState>{t('col.schedule.empty')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={inst.data.map((i) => ({
              key: i.id, title: i.installmentName,
              subtitle: `${i.transactionNo} · ${i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate))}`,
              trailing: <span className="flex flex-col items-end gap-1"><span className="font-medium text-ink tabular-nums">{formatVnd(i.outstanding)}</span>
                <InstallmentPill status={i.status}>{t(`col.status.${i.status}`, { defaultValue: i.status })}</InstallmentPill></span>,
              detail: `${formatVnd(i.amountPaid)} / ${formatVnd(i.amountDue)}`,
            }))} />
            <div className="hidden overflow-x-auto md:block"><table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('portal.dealNo')}</th><th>{t('col.installment.name')}</th><th>{t('col.installment.dueDate')}</th>
                <th className="text-right">{t('col.installment.due')}</th><th className="text-right">{t('col.installment.paid')}</th>
                <th className="text-right">{t('col.installment.outstanding')}</th><th>{t('col.statusLabel')}</th>
              </tr></thead>
              <tbody>
                {inst.data.map((i) => (
                  <tr key={i.id} className="border-t border-line">
                    <td className="font-mono">{i.transactionNo}</td><td className="whitespace-nowrap">{i.installmentName}</td>
                    <td className={i.dueDate ? 'whitespace-nowrap' : 'min-w-40 text-ink-muted'}>{i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate))}</td>
                    <td className="whitespace-nowrap text-right tabular-nums">{formatVnd(i.amountDue)}</td>
                    <td className={i.amountPaid > 0 ? 'whitespace-nowrap text-right tabular-nums' : 'whitespace-nowrap text-right text-ink-subtle'}>{i.amountPaid > 0 ? formatVnd(i.amountPaid) : '—'}</td>
                    <td className="whitespace-nowrap text-right font-medium tabular-nums">{formatVnd(i.outstanding)}</td>
                    <td><InstallmentPill status={i.status}>{t(`col.status.${i.status}`, { defaultValue: i.status })}</InstallmentPill></td>
                  </tr>
                ))}
              </tbody>
            </table></div>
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
            <div className="hidden overflow-x-auto md:block"><table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('col.receipt.no')}</th><th>{t('col.receipt.receivedDate')}</th><th>{t('col.receipt.channel')}</th><th>{t('portal.dealNo')}</th>
                <th className="text-right">{t('col.receipt.amount')}</th>
              </tr></thead>
              <tbody>
                {receipts.data.map((r) => (
                  <tr key={r.id} className="border-t border-line">
                    <td className="font-mono">{r.receiptNo}</td><td>{formatDate(r.receivedDate)}</td>
                    <td>{t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel })}</td><td className="font-mono">{r.transactionNo ?? '–'}</td>
                    <td className="whitespace-nowrap text-right font-medium tabular-nums">{formatVnd(r.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table></div>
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
                    <td className="whitespace-nowrap text-right tabular-nums">{formatVnd(n.totalAmount)}</td>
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
                <li key={h.id} className="rounded-lg border border-line p-3">
                  <div className="flex flex-wrap items-center justify-between gap-2"><span className="font-medium">{h.propertyCode ?? `#${h.propertyId}`}</span>
                    <TonePill tone={h.actualHandoverAt ? 'success' : h.appointmentAt ? 'info' : 'neutral'}>{t(`hdo.status.${h.status}`, { defaultValue: h.status })}</TonePill></div>
                  {h.appointmentAt && <div>{t('portal.appointment')}: {formatDateTime(h.appointmentAt)}{h.appointmentLocation && ` – ${h.appointmentLocation}`}</div>}
                  {h.actualHandoverAt && <div>{t('portal.handedOverAt')}: {formatDateTime(h.actualHandoverAt)}</div>}
                  {h.openDefects > 0 && <div className="text-warning-fg">{t('portal.openDefects', { count: h.openDefects })}</div>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
    </>
  );
}
