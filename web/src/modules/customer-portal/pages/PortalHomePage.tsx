import { useTranslation } from 'react-i18next';
import { CalendarClock, KeyRound } from 'lucide-react';
import { Badge, Card, DataTable, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader, type DataColumn } from '../../../design-system';
import { formatCompact } from '../../../design-system/charts/format';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { InstallmentPill, SalesStagePill } from '../../../domain-ui/StatusPills';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import {
  nextDue, outstandingByDeal, type PortalDeal, type PortalInstallment, type PortalPenaltyNotice, type PortalReceipt, useMyDeals, useMyHandovers, useMyInstallments, useMyPaymentTerms, useMyPenaltyNotices, useMyReceipts,
} from '../api';

/** Today in the business time zone (UTC+7). */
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
  // phones: each list as cards (ui-polish 2026-12) instead of tables cut off at the right edge; DataTable from md up
  const narrow = useMediaQuery('(max-width: 767px)');
  if (deals.isPending) return <Loading />;
  if (deals.isError) return <ErrorState error={deals.error} onRetry={() => void deals.refetch()} />;
  const owed = outstandingByDeal(inst.data ?? []);
  const money = (v: number) => formatVnd(v);
  const items = inst.data ?? [];
  const totalOwed = items.reduce((a, i) => a + i.outstanding, 0);
  const totalPaid = items.reduce((a, i) => a + i.amountPaid, 0);
  const totalDue = items.reduce((a, i) => a + i.amountDue, 0);
  const next = nextDue(items, today());
  const role = (d: PortalDeal) => t(`portal.roleValue.${d.partyRole}`, { defaultValue: d.partyRole })
    + (d.ownershipPct != null && d.ownershipPct < 100 ? ` · ${t('portal.ownership', { pct: d.ownershipPct })}` : '');
  const dueText = (days: number) => (days > 0 ? t('portal.dueIn', { count: days }) : days === 0 ? t('portal.dueToday') : t('portal.overdueBy', { count: -days }));
  const owedCell = (id: number) => (!owed.has(id) ? t('portal.noSchedule') : (owed.get(id) ?? 0) > 0 ? money(owed.get(id) ?? 0) : t('portal.paidUp'));
  // the role column only earns its place when the roles differ (co-owners, shares); a list of "Người mua" says nothing
  const showRole = new Set(deals.data.map(role)).size > 1;
  // KPI money reads "12,21 tỷ ₫"; the exact amount is on hover and, for what is owed, on the line below
  const compact = (v: number) => <span title={formatVnd(v)}>{formatCompact(v, 'VND', true)}</span>;
  const stage = (d: PortalDeal) => <SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill>;
  const instPill = (i: PortalInstallment) => <InstallmentPill status={i.status}>{t(`col.status.${i.status}`, { defaultValue: i.status })}</InstallmentPill>;
  const dueOf = (i: PortalInstallment) => (i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? formatDate(i.dueDate)));
  const dealCols: DataColumn<PortalDeal>[] = [
    { key: 'unit', header: t('portal.unit'), cell: (d) => <span className="font-medium">{d.propertyCode ?? `#${d.propertyId}`}</span> },
    { key: 'no', header: t('portal.dealNo'), cell: (d) => <span className="font-mono">{d.transactionNo}</span> },
    ...(showRole ? [{ key: 'role', header: t('portal.role'), cell: (d: PortalDeal) => <span className="whitespace-nowrap">{role(d)}</span> }] : []),
    { key: 'status', header: t('col.statusLabel'), cell: stage },
    { key: 'owed', header: t('portal.owed'), numeric: true,
      cell: (d) => <span className={owed.get(d.id) ? 'whitespace-nowrap font-medium' : 'whitespace-nowrap text-ink-subtle'}>{owedCell(d.id)}</span> },
  ];
  const instCols: DataColumn<PortalInstallment>[] = [
    { key: 'no', header: t('portal.dealNo'), cell: (i) => <span className="font-mono">{i.transactionNo}</span> },
    { key: 'name', header: t('col.installment.name'), value: (i) => i.installmentName, className: 'min-w-[10rem]' },
    { key: 'due', header: t('col.installment.dueDate'),
      cell: (i) => <span className={i.dueDate ? 'num whitespace-nowrap' : 'inline-block min-w-40 text-ink-muted'}>{dueOf(i)}</span> },
    { key: 'amountDue', header: t('col.installment.due'), numeric: true, cell: (i) => money(i.amountDue) },
    { key: 'paid', header: t('col.installment.paid'), numeric: true,
      cell: (i) => (i.amountPaid > 0 ? money(i.amountPaid) : <span className="text-ink-subtle">—</span>) },
    { key: 'outstanding', header: t('col.installment.outstanding'), numeric: true, cell: (i) => <span className="font-medium">{money(i.outstanding)}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: instPill },
  ];
  const receiptCols: DataColumn<PortalReceipt>[] = [
    { key: 'no', header: t('col.receipt.no'), cell: (r) => <span className="font-mono">{r.receiptNo}</span> },
    { key: 'date', header: t('col.receipt.receivedDate'), cell: (r) => <span className="num">{formatDate(r.receivedDate)}</span> },
    { key: 'channel', header: t('col.receipt.channel'), value: (r) => t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel }) },
    { key: 'deal', header: t('portal.dealNo'), cell: (r) => <span className="font-mono">{r.transactionNo ?? '–'}</span> },
    { key: 'amount', header: t('col.receipt.amount'), numeric: true, cell: (r) => <span className="font-medium">{money(r.amount)}</span> },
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
      {inst.data && (
        <KeyFigures items={[
          { label: t('portal.kpiOwed'), value: compact(totalOwed), emphasis: true, hint: <span className="num">{formatVnd(totalOwed)}</span> },
          { label: t('portal.kpiPaid'), value: compact(totalPaid),
            hint: totalDue > 0 ? t('portal.kpiPaidHint', { pct: `${((totalPaid / totalDue) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %` }) : undefined },
          next ? { label: t('portal.kpiNext'), value: compact(next.item.outstanding),
            hint: <span title={`${next.item.installmentName} · ${formatDate(next.item.dueDate)}`}>
              <span className={next.days < 0 ? 'font-medium text-danger-fg' : 'font-medium text-ink-muted'}>{dueText(next.days)}</span> · {formatDate(next.item.dueDate)}</span> }
            : { label: t('portal.kpiNext'), value: '—', hint: t('portal.kpiNone') },
          { label: t('portal.kpiUnits'), value: String(new Set(deals.data.map((d) => d.propertyId)).size),
            hint: t('portal.kpiUnitsHint', { count: deals.data.filter((d) => d.isActive).length }) },
        ]} />
      )}
      <div className="grid gap-4">
        <Card title={t('portal.deals')} padding="none">
          {deals.data.length === 0 ? <EmptyState size="sm">{t('portal.noDeals')}</EmptyState>
            : narrow ? (
              <MobileCardList items={deals.data.map((d) => ({
                key: d.id, title: d.propertyCode ?? `#${d.propertyId}`,
                subtitle: showRole ? `${d.transactionNo} · ${role(d)}` : d.transactionNo,
                trailing: stage(d), detail: `${t('portal.owed')}: ${owedCell(d.id)}`,
              }))} />
            )
            : <DataTable caption={t('portal.deals')} columns={dealCols} rows={deals.data} rowKey={(d) => d.id} />}
        </Card>

        <Card title={t('portal.schedule')} padding="none">
          {inst.isError ? <div className="p-4"><ErrorState error={inst.error} /></div> : !inst.data?.length ? <EmptyState size="sm">{t('col.schedule.empty')}</EmptyState>
            : narrow ? (
              <MobileCardList items={inst.data.map((i) => ({
                key: i.id, title: i.installmentName, subtitle: `${i.transactionNo} · ${dueOf(i)}`,
                trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{money(i.outstanding)}</span>{instPill(i)}</span>,
                detail: `${money(i.amountPaid)} / ${money(i.amountDue)}`,
              }))} />
            )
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
            : narrow ? (
              <MobileCardList items={receipts.data.map((r) => ({
                key: r.id, title: r.receiptNo,
                subtitle: [formatDate(r.receivedDate), t(`col.channel.${r.receiptChannel}`, { defaultValue: r.receiptChannel }), r.transactionNo].filter(Boolean).join(' · '),
                trailing: <span className="num font-medium text-ink">{money(r.amount)}</span>,
              }))} />
            )
            : <DataTable caption={t('portal.receipts')} columns={receiptCols} rows={receipts.data} rowKey={(r) => r.id} />}
        </Card>

        {!!penalties.data?.length && (
          <Card title={t('latePenalty.portalTitle')} description={t('latePenalty.portalHint')} padding="none">
            {narrow ? (
              <MobileCardList items={penalties.data.map((n) => ({
                key: n.id, title: n.noticeNo, subtitle: [n.transactionNo, formatDate(n.periodTo)].filter(Boolean).join(' · '),
                trailing: <span className="num font-medium text-ink">{money(n.totalAmount)}</span>,
              }))} />
            ) : <DataTable caption={t('latePenalty.portalTitle')} columns={penaltyCols} rows={penalties.data} rowKey={(n) => n.id} />}
          </Card>
        )}

        <Card title={t('portal.handovers')}>
          {handovers.isError ? <ErrorState error={handovers.error} /> : !handovers.data?.length ? <EmptyState size="sm" icon={<KeyRound />}>{t('portal.noHandovers')}</EmptyState> : (
            <ul className="grid gap-2 text-sm sm:grid-cols-2">
              {handovers.data.map((h) => (
                <li key={h.id} className="flex flex-col gap-1.5 rounded-lg border border-line bg-surface p-3">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="text-body font-semibold">{h.propertyCode ?? `#${h.propertyId}`}</span>
                    <Badge tone={h.actualHandoverAt ? 'success' : h.appointmentAt ? 'info' : 'neutral'}>{t(`hdo.status.${h.status}`, { defaultValue: h.status })}</Badge>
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
