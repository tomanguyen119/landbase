import { Download, FileText } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, KeyFigures, Loading, Timeline, cx } from '../../../design-system';
import { openGeneratedDocument } from '../../../domain-ui/documentGeneration';
import { SalesStagePill, TonePill } from '../../../domain-ui/StatusPills';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import type { Activity } from '../api';
import {
  customerTotals, useCustomerActivities, useCustomerDeals, useCustomerGeneratedDocuments, useDealContracts, useDealSchedules,
  type CustomerContract, type CustomerDeal, type CustomerSchedule,
} from '../customer360';

const contractTone = (s: string) =>
  s === 'SIGNED' ? 'success' as const : s === 'APPROVED' ? 'info' as const : ['LEGAL_REVIEW', 'PENDING_APPROVAL'].includes(s) ? 'warning' as const
    : ['CANCELLED', 'REJECTED', 'TERMINATED'].includes(s) ? 'danger' as const : 'neutral' as const;
const pctText = (x: number) => `${x.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %`;

/**
 * Customer 360 (customer detail): deals, contracts with paid progress, the care timeline and generated documents, each read through the
 * owning module's endpoint and each shown only with its view permission. Every figure is summed from those reads; nothing is estimated.
 */
export function useCustomer360(customerId: number) {
  const canDeals = useCan('sal.transaction.view');
  const canContracts = useCan('ctr.contract.view');
  const canSchedules = useCan('col.schedule.view');
  const canActivities = useCan('crm.activity.view');
  const canDocs = useCan('doc.document.view');
  const deals = useCustomerDeals(customerId, canDeals);
  const dealIds = (deals.data?.items ?? []).map((d) => d.id);
  const contracts = useDealContracts(dealIds, canContracts && !!deals.data);
  const schedules = useDealSchedules(dealIds, canSchedules && !!deals.data);
  const activities = useCustomerActivities(customerId, canActivities);
  const docs = useCustomerGeneratedDocuments(canContracts ? (contracts.data ?? []).map((c) => c.id) : [], dealIds,
    canDocs && !!deals.data && (!canContracts || !!contracts.data));
  return { can: { deals: canDeals, contracts: canContracts, schedules: canSchedules, activities: canActivities, docs: canDocs },
    deals, contracts, schedules, activities, docs };
}
type C360 = ReturnType<typeof useCustomer360>;

export function CustomerKeyFigures({ c }: { c: C360 }) {
  const { t } = useTranslation();
  if (!c.can.deals || !c.deals.data) return null;
  const items = c.deals.data.items;
  const tot = customerTotals(c.contracts.data, c.schedules.data);
  const overdue = (c.schedules.data ?? []).reduce((a, s) => a + s.installments.filter((i) => i.status === 'OVERDUE').length, 0);
  const figures = [
    { label: t('crm.c360.kpiDeals'), value: String(items.length), hint: t('crm.c360.kpiDealsHint', { count: items.filter((d) => d.isActive).length }) },
    ...(c.can.contracts && c.contracts.data ? [
      { label: t('crm.c360.kpiContracts'), value: String(tot.contractCount), hint: t('crm.c360.kpiContractsHint', { count: tot.signedCount }) },
      { label: t('crm.c360.kpiValue'), value: formatVnd(tot.contractValue), emphasis: true, hint: t('crm.c360.kpiValueHint') },
    ] : []),
    ...(c.can.schedules && c.schedules.data && tot.paid !== null && tot.outstanding !== null ? [
      { label: t('crm.c360.kpiPaid'), value: formatVnd(tot.paid),
        hint: tot.scheduled ? t('crm.c360.kpiPaidHint', { pct: pctText((tot.paid / tot.scheduled) * 100) }) : undefined },
      { label: t('crm.c360.kpiOutstanding'), value: formatVnd(tot.outstanding),
        hint: <span className={cx(overdue > 0 && 'font-medium text-danger-fg')}>{overdue > 0 ? t('crm.c360.kpiOverdue', { count: overdue }) : t('crm.c360.kpiNoneOverdue')}</span> },
    ] : []),
  ];
  return <KeyFigures items={figures} />;
}

function PaidBar({ s }: { s: CustomerSchedule }) {
  const { t } = useTranslation();
  const pct = s.totalAmount > 0 ? Math.min(100, (s.totalPaid / s.totalAmount) * 100) : 0;
  return (
    <div className="mt-2">
      <div className="h-1.5 overflow-hidden rounded-full bg-surface-2" role="progressbar" aria-valuenow={Math.round(pct)} aria-valuemin={0} aria-valuemax={100}
        aria-label={t('crm.c360.kpiPaid')}>
        <div className="h-full rounded-full bg-success" style={{ width: `${Math.max(pct, s.totalPaid > 0 ? 1.5 : 0)}%` }} />
      </div>
      <div className="mt-1 flex justify-between gap-2 text-xs text-ink-muted tabular-nums">
        <span className="truncate">{t('crm.c360.paidOf', { paid: formatVnd(s.totalPaid), total: formatVnd(s.totalAmount) })}</span>
        <span className="shrink-0 font-medium text-ink">{pctText(pct)}</span>
      </div>
    </div>
  );
}

export function CustomerContractsCard({ c, className }: { c: C360; className?: string }) {
  const { t } = useTranslation();
  if (!c.can.deals || !c.can.contracts) return null;
  const deals = new Map((c.deals.data?.items ?? []).map((d) => [d.id, d] as const));
  const sched = new Map((c.schedules.data ?? []).map((s) => [s.transactionId, s] as const));
  const list: CustomerContract[] = [...(c.contracts.data ?? [])].sort((a, b) => (b.signedDate ?? b.expectedSignDate).localeCompare(a.signedDate ?? a.expectedSignDate));
  return (
    <Card className={className} title={t('crm.c360.contracts')}>
      {c.deals.isError ? <ErrorState error={c.deals.error} /> : c.contracts.error ? <ErrorState error={c.contracts.error} />
        : !c.contracts.data ? <Loading /> : list.length === 0 ? <EmptyState compact>{t('crm.c360.contractsEmpty')}</EmptyState> : (
        <ul className="-my-3 divide-y divide-line">
          {list.map((k) => {
            const s = sched.get(k.transactionId);
            return (
              <li key={k.id} className="py-3.5">
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <Link className="font-medium text-ink hover:underline" to={`/app/contracts/${k.id}`}>{k.contractNo}</Link>
                    <div className="truncate text-xs text-ink-muted">
                      {[deals.get(k.transactionId)?.propertyCode, k.transactionNo,
                        k.signedDate ? t('crm.c360.signedOn', { date: formatDate(k.signedDate) }) : t('crm.c360.expectedSign', { date: formatDate(k.expectedSignDate) })]
                        .filter(Boolean).join(' · ')}
                    </div>
                  </div>
                  <div className="flex shrink-0 flex-col items-end gap-1">
                    <span className="text-sm font-semibold tabular-nums text-ink">{formatVnd(k.contractValueIncVat)}</span>
                    <TonePill tone={contractTone(k.status)}>{t(`ctr.status.${k.status}`, { defaultValue: k.status })}</TonePill>
                  </div>
                </div>
                {c.can.schedules && s && s.totalAmount > 0 && <PaidBar s={s} />}
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

export function CustomerDealsCard({ c, className }: { c: C360; className?: string }) {
  const { t } = useTranslation();
  if (!c.can.deals) return null;
  const list: CustomerDeal[] = [...(c.deals.data?.items ?? [])].sort((a, b) => Number(b.isActive) - Number(a.isActive) || b.statusChangedAt.localeCompare(a.statusChangedAt));
  return (
    <Card className={className} title={t('crm.c360.deals')}>
      {c.deals.isPending ? <Loading /> : c.deals.isError ? <ErrorState error={c.deals.error} onRetry={() => void c.deals.refetch()} />
        : list.length === 0 ? <EmptyState compact>{t('crm.c360.dealsEmpty')}</EmptyState> : (
        <ul className="-my-3 divide-y divide-line">
          {list.map((d) => (
            <li key={d.id} className={cx('flex items-center justify-between gap-3 py-3', !d.isActive && 'opacity-60')}>
              <div className="min-w-0">
                <Link className="font-medium text-ink hover:underline" to={`/app/transactions/${d.id}`}>{d.propertyCode ?? `#${d.propertyId}`}</Link>
                <div className="truncate text-xs text-ink-muted">{d.transactionNo} · {t('crm.c360.since', { date: formatDate(d.statusChangedAt) })}</div>
              </div>
              <span className="shrink-0"><SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill></span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

export function CustomerActivitiesCard({ c, className }: { c: C360; className?: string }) {
  const { t } = useTranslation();
  const types = useCatalogue(CATALOGUES.activityType);
  if (!c.can.activities) return null;
  const all = c.activities.data ?? [];
  const upcoming = all.filter((a) => !a.doneAt).sort((a, b) => (a.dueAt ?? a.createdAt).localeCompare(b.dueAt ?? b.createdAt));
  const done = all.filter((a) => a.doneAt).sort((a, b) => b.doneAt!.localeCompare(a.doneAt!));
  const item = (a: Activity) => ({
    key: String(a.id), title: a.subject, note: a.content ?? undefined,
    meta: `${catalogueLabel(types.data, a.activityType)} · ${a.doneAt ? formatDateTime(a.doneAt) : a.dueAt ? t('crm.c360.dueOn', { date: formatDateTime(a.dueAt) }) : t('crm.activity.pending')}`,
    tone: a.doneAt ? 'success' as const : 'warning' as const,
  });
  return (
    <Card className={className} title={t('crm.c360.activities')}>
      {c.activities.isPending ? <Loading /> : c.activities.isError ? <ErrorState error={c.activities.error} onRetry={() => void c.activities.refetch()} />
        : all.length === 0 ? <EmptyState compact>{t('crm.activity.empty')}</EmptyState> : (
        <div className="flex flex-col gap-5">
          {upcoming.length > 0 && (
            <section>
              <h3 className="mb-3 text-xs font-semibold uppercase tracking-wide text-ink-subtle">{t('crm.c360.upcoming')} · {upcoming.length}</h3>
              <Timeline items={upcoming.map(item)} />
            </section>
          )}
          {done.length > 0 && (
            <section>
              <h3 className="mb-3 text-xs font-semibold uppercase tracking-wide text-ink-subtle">{t('crm.c360.done')} · {done.length}</h3>
              <Timeline items={done.map(item)} />
            </section>
          )}
        </div>
      )}
    </Card>
  );
}

export function CustomerDocumentsCard({ c, className }: { c: C360; className?: string }) {
  const { t } = useTranslation();
  const [openError, setOpenError] = useState<unknown>(null);
  if (!c.can.docs || !c.can.deals) return null;
  // generated .docx files plus the signed copy recorded on each signed contract, newest first
  const signed = (c.contracts.data ?? []).filter((k) => k.signedDocumentId).map((k) => ({
    key: `s${k.id}`, title: k.contractNo,
    sub: [t('crm.c360.signedCopy'), k.signedDate && t('crm.c360.signedOn', { date: formatDate(k.signedDate) })].filter(Boolean).join(' · '),
    at: k.signedDate ?? '', documentId: k.signedDocumentId!, version: undefined as number | undefined }));
  const generated = (c.docs.data ?? []).map((d) => ({
    key: `g${d.id}`, title: d.sourceReference,
    sub: `${t(`docgen.type.${d.documentType}`, { defaultValue: d.documentType })} · ${formatDateTime(d.createdAt)}`, at: d.createdAt, documentId: d.documentId, version: d.documentVersionNo as number | undefined }));
  const list = c.docs.data ? [...generated, ...signed].sort((a, b) => b.at.localeCompare(a.at)) : undefined;
  return (
    <Card className={className} title={t('crm.c360.documents')}>
      {openError !== null && <div className="mb-2"><ErrorState error={openError} /></div>}
      {c.docs.error ? <ErrorState error={c.docs.error} /> : !list ? <Loading /> : list.length === 0 ? <EmptyState compact>{t('crm.c360.documentsEmpty')}</EmptyState> : (
        <ul className="-my-3 divide-y divide-line">
          {list.map((d) => (
            <li key={d.key} className="flex items-center gap-3 py-3">
              <span aria-hidden className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-primary-soft text-primary-dark ring-1 ring-inset ring-line dark:text-teal">
                <FileText className="h-4 w-4" />
              </span>
              <div className="min-w-0 flex-1">
                <div className="truncate text-sm font-medium text-ink" title={d.title}>{d.title}</div>
                {d.sub && <div className="truncate text-xs text-ink-muted">{d.sub}</div>}
              </div>
              <Button variant="ghost" className="shrink-0" aria-label={`${t('docgen.download')} – ${d.title}`} title={t('docgen.download')}
                onClick={() => { setOpenError(null); openGeneratedDocument(d.documentId, d.version).catch(setOpenError); }}>
                <Download className="h-4 w-4" aria-hidden /><span className="sr-only sm:not-sr-only">{t('docgen.download')}</span>
              </Button>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
