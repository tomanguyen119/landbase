import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ChevronRight } from 'lucide-react';
import { Link, useNavigate, useParams } from 'react-router';
import {
  ActionBar, Button, Card, DataTable, DatePicker, Dialog, EmptyState, ErrorState, KeyFigures, Loading, PageHeader, Textarea, Timeline, useToast, type DataColumn,
  type TimelineItem,
} from '../../../design-system';
import { PHONE_QUERY, useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { formatDate, formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { SalesTransactionPicker } from '../../../platform/pickers';
import { type HandoverItem, type HandoverPlan, useAddItem, useItems, usePlan, usePlanAction } from '../api';
import { planActions } from '../logic';
import { HdoStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

/** A handover plan: its approval, the units in it and their handover status. */
export function HandoverPlanDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = usePlan(id);
  const items = useItems({ planId: id });
  const canManage = useCan('hdo.plan.manage');
  const action = usePlanAction();
  const toast = useToast();
  const navigate = useNavigate();
  const phone = useMediaQuery(PHONE_QUERY);
  const names = useUserNames(q.data ? [q.data.createdBy, q.data.approvedBy, q.data.ownerUserId] : []);
  const [dialog, setDialog] = useState<'add' | 'cancel' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  const actions = planActions(p, canManage);
  // people by name, the history as a timeline, a key-figure strip (ui-polish 2026-12)
  const who = (uid: number | null | undefined) => (uid ? names.data?.[uid] ?? `#${uid}` : '');
  const trail: TimelineItem[] = [
    { key: 'created', title: t('hdo.trail.created'), meta: [who(p.createdBy), formatDateTime(p.createdAt)].filter(Boolean).join(' · '), note: p.note ?? undefined },
    ...(p.approvedAt ? [{ key: 'approved', title: t('hdo.trail.approved'), tone: 'success' as const,
      meta: [who(p.approvedBy), formatDateTime(p.approvedAt)].filter(Boolean).join(' · ') }] : []),
    ...(p.closeReason ? [{ key: 'cancelled', title: t('hdo.trail.cancelled'), tone: 'danger' as const, note: p.closeReason }] : []),
  ];
  const pct = p.itemCount > 0 ? Math.round((p.handedOverCount / p.itemCount) * 100) : 0;
  const days = Math.round((Date.parse(p.plannedEnd) - Date.parse(p.plannedStart)) / 86_400_000) + 1;
  const buttons = actions.length > 0 && (
    <>
      {actions.includes('submit') && (
        <Button variant="primary" loading={action.isPending} onClick={() => action.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion },
          { onSuccess: () => toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t('hdo.plan.submit') }) }) })}>
          {t('hdo.plan.submit')}
        </Button>
      )}
      {actions.includes('addItem') && <Button variant="primary" onClick={() => setDialog('add')}>{t('hdo.item.add')}</Button>}
      {actions.includes('cancel') && <Button variant="ghost" className="!text-danger-fg" onClick={() => setDialog('cancel')}>{t('hdo.plan.cancel')}</Button>}
    </>
  );
  const unitLabel = (i: HandoverItem) => i.propertyCode ?? `#${i.propertyId}`;
  const when = (i: HandoverItem) => (i.appointmentAt ? formatDateTime(i.appointmentAt) : formatDate(i.plannedDate));
  const columns: DataColumn<HandoverItem>[] = [
    { key: 'property', header: t('hdo.item.property'), cell: (i) => (
      <><Link className="text-link underline-offset-2 hover:underline" to={`/app/handover-items/${i.id}`}>{unitLabel(i)}</Link>
        {i.attemptNo > 1 && <span className="ml-1 text-caption text-ink-muted">({t('hdo.item.attempt', { n: i.attemptNo })})</span>}</>
    ) },
    { key: 'transaction', header: t('hdo.item.transaction'), value: (i) => i.transactionNo },
    { key: 'date', header: t('hdo.item.plannedDate'), cell: (i) => <span className="num whitespace-nowrap">{when(i)}</span> },
    { key: 'status', header: t('hdo.statusLabel'), cell: (i) => <HdoStatus status={i.status} t={t} /> },
  ];
  return (
    <>
      <PageHeader title={`${t('hdo.plan.title')} ${p.planNo}`} actions={!phone && buttons}>
        <span className="flex flex-wrap items-center gap-2 text-sm">
          <HdoStatus status={p.status} t={t} /> {p.planName} · {formatDate(p.plannedStart)} – {formatDate(p.plannedEnd)}
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'hdo.HandoverPlan', id, label: p.planNo }} />
      {action.isError && <div className="mb-3"><ErrorState error={action.error} /></div>}
      {p.status === 'PENDING_APPROVAL' && <p className="mb-3 text-sm text-ink-muted">{t('hdo.plan.pendingHint')}</p>}
      <KeyFigures items={[
        { label: t('hdo.plan.kpiUnits'), value: formatNumber(p.itemCount),
          hint: p.itemCount > p.handedOverCount ? t('hdo.plan.kpiUnitsHint', { count: p.itemCount - p.handedOverCount }) : undefined },
        { label: t('hdo.plan.kpiDone'), value: formatNumber(p.handedOverCount), emphasis: true },
        { label: t('hdo.plan.kpiPct'), value: `${pct} %`,
          hint: <span className="mt-1.5 block h-1.5 overflow-hidden rounded-full bg-surface-2" role="presentation">
            <span className="block h-full rounded-full bg-success" style={{ width: `${Math.max(pct, p.handedOverCount > 0 ? 2 : 0)}%` }} /></span> },
        { label: t('hdo.plan.kpiPeriod'), value: `${formatDate(p.plannedStart)} – ${formatDate(p.plannedEnd)}`,
          hint: t('hdo.plan.kpiDays', { count: days, owner: who(p.ownerUserId) || '—' }) },
      ]} />
      <div className="grid items-start gap-4 lg:grid-cols-3">
      <Card className="min-w-0 lg:col-span-2" title={t('hdo.item.list')} padding={phone ? 'sm' : 'none'}>
        {phone ? (
          items.isPending ? <Loading /> : items.isError ? <ErrorState error={items.error} onRetry={() => void items.refetch()} /> : items.data.items.length === 0 ? (
            <EmptyState size="sm">{t('hdo.item.empty')}</EmptyState>
          ) : (
            // Phones: one large tappable card per unit (field staff open a unit on site).
            <ul className="flex flex-col gap-2" data-testid="hdo-unit-cards">
              {items.data.items.map((i) => (
                <li key={i.id}>
                  <Link to={`/app/handover-items/${i.id}`}
                    className="flex min-h-14 items-center gap-3 rounded-lg border border-line bg-surface px-3 py-2.5 outline-none hover:bg-surface-2 focus-visible:ring-2 focus-visible:ring-primary/60">
                    <span className="min-w-0 flex-1">
                      <span className="flex flex-wrap items-center gap-2">
                        <span className="text-body font-semibold text-ink">{unitLabel(i)}</span>
                        <HdoStatus status={i.status} t={t} />
                      </span>
                      <span className="mt-0.5 block truncate text-caption text-ink-muted">
                        {[i.transactionNo, when(i), i.attemptNo > 1 ? t('hdo.item.attempt', { n: i.attemptNo }) : null].filter(Boolean).join(' · ')}
                      </span>
                    </span>
                    <ChevronRight className="h-5 w-5 shrink-0 text-ink-subtle" aria-hidden />
                  </Link>
                </li>
              ))}
            </ul>
          )
        ) : (
          <DataTable caption={t('hdo.item.list')} columns={columns} rows={items.data?.items ?? []} rowKey={(i) => i.id} loading={items.isPending}
            error={items.isError ? items.error : undefined} onRetry={() => void items.refetch()} empty={t('hdo.item.empty')}
            onRowClick={(i) => void navigate(`/app/handover-items/${i.id}`)} rowLabel={(i) => `${unitLabel(i)} – ${t(`hdo.status.${i.status}`)}`} />
        )}
      </Card>
      <div className="grid min-w-0 gap-4">
        <Card title={t('hdo.plan.trail')}>
          <Timeline items={trail} />
        </Card>
        <ApprovalTrail documentType="HANDOVER_PLAN" documentId={id} />
      </div>
      </div>
      {dialog === 'add' && <AddItemDialog plan={p} onClose={() => setDialog(null)} />}
      {dialog === 'cancel' && <CancelPlanDialog plan={p} onClose={() => setDialog(null)} />}
      {phone && buttons && <ActionBar label={t('hdo.mobile.actions')} testId="hdo-action-bar">{buttons}</ActionBar>}
    </>
  );
}

function AddItemDialog({ plan, onClose }: { plan: HandoverPlan; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useAddItem();
  const [tx, setTx] = useState('');
  const [date, setDate] = useState('');
  return (
    <Dialog open title={t('hdo.item.add')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ planId: plan.id, transactionId: Number(tx), plannedDate: date || undefined },
          { onSuccess: (i) => { onClose(); void navigate(`/app/handover-items/${i.id}`); } });
      }}>
        <SalesTransactionPicker label={t('pickers.label.dealToHandOver')} projectId={plan.projectId} value={tx ? Number(tx) : null}
          onChange={(v) => setTx(v === null ? '' : String(v))} required />
        <DatePicker label={t('hdo.item.plannedDate')} min={plan.plannedStart} max={plan.plannedEnd} value={date} onChange={setDate} />
        <p className="text-caption text-ink-muted">{t('hdo.item.addHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!tx}>{t('hdo.item.add')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function CancelPlanDialog({ plan, onClose }: { plan: HandoverPlan; onClose: () => void }) {
  const { t } = useTranslation();
  const m = usePlanAction();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('hdo.plan.cancel')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: plan.id, action: 'cancel', rowVersion: plan.rowVersion, reason: reason.trim() }, { onSuccess: onClose });
      }}>
        <Textarea label={t('hdo.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required rows={3} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('hdo.plan.cancel')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
