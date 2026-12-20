import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, KeyFigures, Loading, MobileCardList, PageHeader, Timeline, type TimelineItem } from '../../../design-system';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { formatDate, formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { SalesTransactionPicker } from '../../../platform/pickers';
import { type HandoverPlan, useAddItem, useItems, usePlan, usePlanAction } from '../api';
import { planActions } from '../logic';
import { HdoStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateField } from '../../../design-system/DateInput';

/** A handover plan: its approval, the units in it and their handover status. */
export function HandoverPlanDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = usePlan(id);
  const items = useItems({ planId: id });
  const canManage = useCan('hdo.plan.manage');
  const action = usePlanAction();
  const names = useUserNames(q.data ? [q.data.createdBy, q.data.approvedBy, q.data.ownerUserId] : []);
  const [dialog, setDialog] = useState<'add' | 'cancel' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  const actions = planActions(p, canManage);
  const who = (uid: number | null | undefined) => (uid ? names.data?.[uid] ?? `#${uid}` : '');
  const trail: TimelineItem[] = [
    { key: 'created', title: t('hdo.trail.created'), meta: [who(p.createdBy), formatDateTime(p.createdAt)].filter(Boolean).join(' · '), note: p.note ?? undefined },
    ...(p.approvedAt ? [{ key: 'approved', title: t('hdo.trail.approved'), tone: 'success' as const,
      meta: [who(p.approvedBy), formatDateTime(p.approvedAt)].filter(Boolean).join(' · ') }] : []),
    ...(p.closeReason ? [{ key: 'cancelled', title: t('hdo.trail.cancelled'), tone: 'danger' as const, note: p.closeReason }] : []),
  ];
  const pct = p.itemCount > 0 ? Math.round((p.handedOverCount / p.itemCount) * 100) : 0;
  const days = Math.round((Date.parse(p.plannedEnd) - Date.parse(p.plannedStart)) / 86_400_000) + 1;
  return (
    <>
      <PageHeader title={`${t('hdo.plan.title')} ${p.planNo}`}
        actions={
          <span className="flex flex-wrap gap-2">
            {actions.includes('submit') && (
              <Button variant="primary" loading={action.isPending} onClick={() => action.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion })}>
                {t('hdo.plan.submit')}
              </Button>
            )}
            {actions.includes('addItem') && <Button variant="primary" onClick={() => setDialog('add')}>{t('hdo.item.add')}</Button>}
            {actions.includes('cancel') && <Button variant="ghost" className="!text-danger-fg" onClick={() => setDialog('cancel')}>{t('hdo.plan.cancel')}</Button>}
          </span>
        }>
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
      <Card className="lg:col-span-2" title={t('hdo.item.list')}>
        {items.isPending ? <Loading /> : items.isError ? <ErrorState error={items.error} /> : items.data.items.length === 0 ? (
          <EmptyState>{t('hdo.item.empty')}</EmptyState>
        ) : (
          <>
          <MobileCardList className="-mx-5 -my-3" items={items.data.items.map((i) => ({
            key: i.id, to: `/app/handover-items/${i.id}`,
            title: <>{i.propertyCode ?? `#${i.propertyId}`}{i.attemptNo > 1 && <span className="ml-1 text-xs font-normal text-ink-muted">({t('hdo.item.attempt', { n: i.attemptNo })})</span>}</>,
            subtitle: `${i.transactionNo} · ${i.appointmentAt ? formatDateTime(i.appointmentAt) : formatDate(i.plannedDate)}`,
            trailing: <HdoStatus status={i.status} t={t} />,
          }))} />
          <table className="hidden md:table w-full text-sm">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('hdo.item.property')}</th>
                <th className="px-3 py-2 font-medium">{t('hdo.item.transaction')}</th>
                <th className="px-3 py-2 font-medium">{t('hdo.item.plannedDate')}</th>
                <th className="px-3 py-2 font-medium">{t('hdo.statusLabel')}</th>
              </tr>
            </thead>
            <tbody>
              {items.data.items.map((i) => (
                <tr key={i.id} className="border-t border-line">
                  <td className="px-3 py-2.5"><Link className="text-link underline-offset-2 hover:underline" to={`/app/handover-items/${i.id}`}>{i.propertyCode ?? `#${i.propertyId}`}</Link>
                    {i.attemptNo > 1 && <span className="ml-1 text-xs text-ink-muted">({t('hdo.item.attempt', { n: i.attemptNo })})</span>}</td>
                  <td className="px-3 py-2.5">{i.transactionNo}</td>
                  <td className="px-3 py-2.5">{i.appointmentAt ? formatDateTime(i.appointmentAt) : formatDate(i.plannedDate)}</td>
                  <td className="px-3 py-2.5"><HdoStatus status={i.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
          </>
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
        <DateField label={t('hdo.item.plannedDate')} min={plan.plannedStart} max={plan.plannedEnd} value={date} onChange={(e) => setDate(e.target.value)} />
        <p className="text-xs text-ink-muted">{t('hdo.item.addHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
        <Field label={t('hdo.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('hdo.plan.cancel')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
