import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { PLAN_STATUSES, useCreatePlan, usePlans, useProjectOptions } from '../api';
import { planProgress } from '../logic';
import { HdoStatus, businessToday, inputCls } from './shared';
import { DateField } from '../../../design-system/DateInput';

/** Handover plans of the working legal entity (M21, ADR-022). A plan is approved in the approval inbox before units are added. */
export function HandoverPlansPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const canManage = useCan('hdo.plan.manage');
  const q = usePlans({ status: status || undefined, page });
  return (
    <>
      <PageHeader title={t('hdo.plan.list')} actions={canManage && <Button variant="primary" onClick={() => setCreating(true)}>{t('hdo.plan.create')}</Button>} />
      <p className="mb-3 text-sm text-ink-muted">{t('hdo.plan.pageHint')}</p>
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <select aria-label={t('hdo.statusLabel')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('hdo.all')}</option>
          {PLAN_STATUSES.map((s) => <option key={s} value={s}>{t(`hdo.status.${s}`)}</option>)}
        </select>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('hdo.plan.empty')}</EmptyState>
      ) : (
        <>
          <div className="lb-table-wrap">
            <MobileCardList items={q.data.items.map((p) => ({
              key: p.id, to: `/app/handover-plans/${p.id}`,
              // the page already says "Kế hoạch bàn giao": on a phone the card leads with what follows it ("nhà liền kề Ngọc Lan đợt 2")
              title: <span title={p.planName}>{p.planName.replace(/^kế hoạch bàn giao\s+/i, '').replace(/^./, (c) => c.toUpperCase())}</span>,
              subtitle: `${p.planNo} · ${formatDate(p.plannedStart)} – ${formatDate(p.plannedEnd)}`,
              trailing: <HdoStatus status={p.status} t={t} />,
              // a plan with no units yet shows no "0/0 căn (0%)" line
              detail: p.itemCount > 0 ? <Progress done={p.handedOverCount} total={p.itemCount} pct={planProgress(p)} label={t('hdo.plan.progressValue', { done: p.handedOverCount, total: p.itemCount, pct: planProgress(p) })} /> : undefined,
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead className="bg-surface-2 text-left text-ink-muted">
                <tr>
                  <th className="px-3 py-2 font-medium">{t('hdo.plan.no')}</th>
                  <th className="px-3 py-2 font-medium">{t('hdo.plan.name')}</th>
                  <th className="px-3 py-2 font-medium">{t('hdo.plan.period')}</th>
                  <th className="px-3 py-2 text-right font-medium">{t('hdo.plan.progress')}</th>
                  <th className="px-3 py-2 font-medium">{t('hdo.statusLabel')}</th>
                </tr>
              </thead>
              <tbody>
                {q.data.items.map((p) => (
                  <tr key={p.id} className="border-t border-line">
                    <td className="px-3 py-2"><Link className="font-mono text-link underline-offset-2 hover:underline" to={`/app/handover-plans/${p.id}`}>{p.planNo}</Link></td>
                    <td className="px-3 py-2">{p.planName}</td>
                    <td className="px-3 py-2">{formatDate(p.plannedStart)} – {formatDate(p.plannedEnd)}</td>
                    <td className="px-3 py-2">{p.itemCount > 0 ? <Progress done={p.handedOverCount} total={p.itemCount} pct={planProgress(p)} label={t('hdo.plan.progressValue', { done: p.handedOverCount, total: p.itemCount, pct: planProgress(p) })} /> : <span className="block text-right text-ink-subtle">—</span>}</td>
                    <td className="px-3 py-2"><HdoStatus status={p.status} t={t} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="mt-3 flex items-center justify-between text-sm text-ink-muted">
            <span>{t('hdo.total', { value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((x) => x - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((x) => x + 1)}>›</Button>
            </span>
          </div>
        </>
      )}
      {creating && <CreatePlanDialog onClose={() => setCreating(false)} />}
    </>
  );
}

function CreatePlanDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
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
          note: note.trim() || undefined }, { onSuccess: (p) => { onClose(); void navigate(`/app/handover-plans/${p.id}`); } });
      }}>
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium">{t('hdo.plan.project')}</span>
          <select className={inputCls} value={projectId} onChange={(e) => setProjectId(e.target.value)} required>
            <option value="">—</option>
            {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
          </select>
        </label>
        <Field label={t('hdo.plan.name')} value={name} onChange={(e) => setName(e.target.value)} maxLength={255} required />
        <div className="grid grid-cols-2 gap-3">
          <DateField label={t('hdo.plan.start')} value={start} onChange={(e) => setStart(e.target.value)} required />
          <DateField label={t('hdo.plan.end')} min={start} value={end} onChange={(e) => setEnd(e.target.value)} required />
        </div>
        <Field label={t('hdo.plan.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
        <p className="text-xs text-ink-muted">{t('hdo.plan.createHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!projectId || !name.trim() || !end}>{t('hdo.plan.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Handed-over share as a thin bar with the "6/9 căn (67%)" figure beside it; an empty plan shows only the figure. */
function Progress({ done, total, pct, label }: { done: number; total: number; pct: number; label: string }) {
  return (
    <span className="flex min-w-40 items-center justify-start gap-2.5 md:justify-end">
      {total > 0 && (
        <span className="h-1.5 w-20 shrink-0 overflow-hidden rounded-full bg-surface-2" aria-hidden>
          <span className="block h-full rounded-full bg-success" style={{ width: `${Math.max(pct, done > 0 ? 3 : 0)}%` }} />
        </span>
      )}
      <span className="whitespace-nowrap text-xs tabular-nums text-ink-muted">{label}</span>
    </span>
  );
}
