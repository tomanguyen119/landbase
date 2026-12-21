import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, DatePicker, Dialog, ErrorState, FilterBar, Input, MobileCardList, PageHeader, Pagination, Select, useToast, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { PLAN_STATUSES, type HandoverPlan, useCreatePlan, usePlans, useProjectOptions } from '../api';
import { planProgress } from '../logic';
import { HdoStatus, businessToday } from './shared';

/** Handover plans of the working legal entity (M21, ADR-022). A plan is approved in the approval inbox before units are added. */
export function HandoverPlansPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const canManage = useCan('hdo.plan.manage');
  const q = usePlans({ status: status || undefined, page });
  const phone = useMediaQuery('(max-width: 767px)');
  const progress = (p: HandoverPlan) => t('hdo.plan.progressValue', { done: p.handedOverCount, total: p.itemCount, pct: planProgress(p) });
  const columns: DataColumn<HandoverPlan>[] = [
    { key: 'no', header: t('hdo.plan.no'), cell: (p) => <Link className="font-mono text-link underline-offset-2 hover:underline" to={`/app/handover-plans/${p.id}`}>{p.planNo}</Link> },
    { key: 'name', header: t('hdo.plan.name'), value: (p) => p.planName },
    { key: 'period', header: t('hdo.plan.period'), cell: (p) => <span className="num whitespace-nowrap">{formatDate(p.plannedStart)} – {formatDate(p.plannedEnd)}</span> },
    // a bar beside the handed-over figure; a plan with no units yet shows no "0/0 căn (0%)" noise (ui-polish 2026-12)
    { key: 'progress', header: t('hdo.plan.progress'), numeric: true, value: (p) => planProgress(p),
      cell: (p) => (p.itemCount > 0 ? <Progress done={p.handedOverCount} pct={planProgress(p)} label={progress(p)} /> : <span className="text-ink-subtle">—</span>) },
    { key: 'status', header: t('hdo.statusLabel'), cell: (p) => <HdoStatus status={p.status} t={t} /> },
  ];
  return (
    <>
      <PageHeader title={t('hdo.plan.list')} description={t('hdo.plan.pageHint')}
        actions={canManage && <Button variant="primary" onClick={() => setCreating(true)}>{t('hdo.plan.create')}</Button>}
        toolbar={(
          <FilterBar resultCount={q.data?.total} className="w-full"
            active={status ? [{ key: 'status', label: t(`hdo.status.${status}`), onRemove: () => { setStatus(''); setPage(1); } }] : []}
            onClearAll={() => { setStatus(''); setPage(1); }}>
            <Select label={t('hdo.statusLabel')} hideLabel className="w-full sm:w-56" value={status} placeholder={t('hdo.all')}
              options={PLAN_STATUSES.map((s) => ({ value: s, label: t(`hdo.status.${s}`) }))}
              onChange={(e) => { setStatus(e.target.value); setPage(1); }} />
          </FilterBar>
        )} />
      <Card padding="none">
        {phone && q.data && q.data.items.length > 0 ? (
          // phones: one card per plan instead of a cut-off table (ui-polish 2026-12)
          <MobileCardList items={q.data.items.map((p) => ({
            key: p.id, to: `/app/handover-plans/${p.id}`,
            // the page already says "Kế hoạch bàn giao": the card leads with what follows it ("nhà liền kề Ngọc Lan đợt 2")
            title: <span title={p.planName}>{p.planName.replace(/^kế hoạch bàn giao\s+/i, '').replace(/^./, (c) => c.toUpperCase())}</span>,
            subtitle: `${p.planNo} · ${formatDate(p.plannedStart)} – ${formatDate(p.plannedEnd)}`,
            trailing: <HdoStatus status={p.status} t={t} />,
            detail: p.itemCount > 0 ? <Progress done={p.handedOverCount} pct={planProgress(p)} label={progress(p)} /> : undefined,
          }))} />
        ) : (
          <DataTable caption={t('hdo.plan.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(p) => p.id} loading={q.isPending}
            error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('hdo.plan.empty')}
            onRowClick={(p) => void navigate(`/app/handover-plans/${p.id}`)} rowLabel={(p) => `${p.planNo} – ${p.planName}`} />
        )}
        {q.data && q.data.total > 0 && (
          <div className="border-t border-line px-3 py-2">
            <Pagination page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
          </div>
        )}
      </Card>
      {creating && <CreatePlanDialog onClose={() => setCreating(false)} />}
    </>
  );
}

function CreatePlanDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const toast = useToast();
  const me = useAuthStore((s) => s.me);
  const projects = useProjectOptions();
  const m = useCreatePlan();
  const [projectId, setProjectId] = useState('');
  const [name, setName] = useState('');
  const [start, setStart] = useState(businessToday());
  const [end, setEnd] = useState('');
  const [note, setNote] = useState('');
  return (
    <Dialog open title={t('hdo.plan.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (!me) return;
        m.mutate({ projectId: Number(projectId), planName: name.trim(), plannedStart: start, plannedEnd: end, ownerUserId: me.userId,
          note: note.trim() || undefined }, { onSuccess: (p) => {
          toast.show({ tone: 'success', title: t('hdo.mobile.planCreated', { no: p.planNo }) });
          onClose();
          void navigate(`/app/handover-plans/${p.id}`);
        } });
      }}>
        <Select label={t('hdo.plan.project')} value={projectId} onChange={(e) => setProjectId(e.target.value)} required placeholder="—"
          options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
        <Input label={t('hdo.plan.name')} value={name} onChange={(e) => setName(e.target.value)} maxLength={255} required />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <DatePicker label={t('hdo.plan.start')} value={start} onChange={setStart} required />
          <DatePicker label={t('hdo.plan.end')} min={start} value={end} onChange={setEnd} required />
        </div>
        <Input label={t('hdo.plan.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
        <p className="text-caption text-ink-muted">{t('hdo.plan.createHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!projectId || !name.trim() || !end}>{t('hdo.plan.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Handed-over share as a thin bar with the "6/9 căn (67%)" figure beside it (ui-polish 2026-12). */
function Progress({ done, pct, label }: { done: number; pct: number; label: string }) {
  return (
    <span className="inline-flex min-w-40 items-center justify-start gap-2.5 md:justify-end">
      <span className="h-1.5 w-20 shrink-0 overflow-hidden rounded-full bg-surface-2" aria-hidden>
        <span className="block h-full rounded-full bg-success" style={{ width: `${Math.max(pct, done > 0 ? 3 : 0)}%` }} />
      </span>
      <span className="num whitespace-nowrap text-caption text-ink-muted">{label}</span>
    </span>
  );
}
