import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { Button, Card, cx, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useAuthStore } from '../../../platform/auth/authStore';
import { milestoneActions, useCreateMilestone, useMilestoneAction, useMilestones, useProjectOptions, type Milestone } from '../api';
import { DateInput } from '../../../design-system/DateInput';

const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const tone: Record<string, string> = { PLANNED: 'bg-surface-2 text-ink-muted', REPORTED: 'bg-warning-soft text-warning-fg', CONFIRMED: 'bg-success-soft text-success-fg',
  CANCELLED: 'bg-surface-2 text-ink-muted' };
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

/** Construction milestones of a project: plan, report with the acceptance record, confirm by a second person (dates MILESTONE installments). */
export function MilestonesPage() {
  const { t } = useTranslation();
  const [sp, setSp] = useSearchParams();
  const projectId = Number(sp.get('projectId')) || undefined;
  const projects = useProjectOptions();
  const list = useMilestones(projectId);
  const me = useAuthStore((s) => s.me?.userId);
  const can = { manage: useCan('ops.milestone.manage'), report: useCan('ops.milestone.report'), confirm: useCan('ops.milestone.confirm') };
  const create = useCreateMilestone();
  const act = useMilestoneAction();
  const [f, setF] = useState({ milestoneCode: '', milestoneName: '', plannedDate: '' });
  const run = (m: Milestone, action: ReturnType<typeof milestoneActions>[number]) => {
    if (action === 'report') {
      const reachedDate = window.prompt(t('ops.reachedAsk'), today()) ?? '';
      const doc = Number(window.prompt(t('ops.evidenceAsk')) ?? '');
      if (!reachedDate || !doc) return;
      act.mutate({ id: m.id, action, rowVersion: m.rowVersion, reachedDate, evidenceDocumentId: doc });
    } else if (action === 'confirm') {
      if (window.confirm(t('ops.confirmAsk', { code: m.milestoneCode }))) act.mutate({ id: m.id, action, rowVersion: m.rowVersion });
    } else {
      const reason = window.prompt(t('ops.reasonAsk')) ?? '';
      if (reason.trim()) act.mutate({ id: m.id, action, rowVersion: m.rowVersion, reason });
    }
  };
  return (
    <>
      <PageHeader title={t('ops.title')} />
      <select className={`${inputCls} mb-3`} aria-label={t('ops.project')} value={projectId ?? ''} onChange={(e) => setSp(e.target.value ? { projectId: e.target.value } : {})}>
        <option value="">{t('ops.chooseProject')}</option>
        {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
      </select>
      {[act, create].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {!projectId ? <EmptyState>{t('ops.chooseProject')}</EmptyState> : (
        <>
          <Card>
            {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('ops.none')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('ops.code')}</th><th>{t('ops.name')}</th><th>{t('ops.planned')}</th><th>{t('ops.reached')}</th>
                  <th>{t('ops.dated')}</th><th /><th /></tr></thead>
                <tbody>
                  {list.data.map((m) => (
                    <tr key={m.id} className="border-t border-line align-top">
                      <td className="font-mono">{m.milestoneCode}</td>
                      <td>{m.milestoneName}{m.statusReason && <div className="text-xs text-ink-muted">{t('ops.reason')}: {m.statusReason}</div>}</td>
                      <td>{m.plannedDate ? formatDate(m.plannedDate) : '–'}</td>
                      <td>{m.reachedDate ? formatDate(m.reachedDate) : '–'}{m.evidenceDocumentId && <div className="text-xs text-ink-muted">{t('ops.evidence')} #{m.evidenceDocumentId}</div>}</td>
                      <td>{m.status === 'CONFIRMED' ? m.installmentsDated : ''}</td>
                      <td><span className={cx('lb-pill', tone[m.status])}>{t(`ops.status.${m.status}`)}</span></td>
                      <td className="flex flex-wrap gap-1">
                        {milestoneActions(m, me, can).map((a) => (
                          <Button key={a} variant={a === 'confirm' ? 'primary' : undefined} loading={act.isPending} onClick={() => run(m, a)}>{t(`ops.act.${a}`)}</Button>
                        ))}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            <p className="mt-2 text-xs text-ink-muted">{t('ops.note')}</p>
          </Card>
          {can.manage && (
            <Card title={t('ops.new')} className="mt-4">
              <form className="grid gap-2 sm:grid-cols-4" onSubmit={(e) => {
                e.preventDefault();
                create.mutate({ projectId, milestoneCode: f.milestoneCode, milestoneName: f.milestoneName, plannedDate: f.plannedDate || undefined },
                  { onSuccess: () => setF({ milestoneCode: '', milestoneName: '', plannedDate: '' }) });
              }}>
                <input className={`${inputCls} font-mono`} placeholder={t('ops.code')} aria-label={t('ops.code')} value={f.milestoneCode} required
                  onChange={(e) => setF({ ...f, milestoneCode: e.target.value })} />
                <input className={inputCls} placeholder={t('ops.name')} aria-label={t('ops.name')} value={f.milestoneName} required
                  onChange={(e) => setF({ ...f, milestoneName: e.target.value })} />
                <DateInput className={inputCls} aria-label={t('ops.planned')} value={f.plannedDate} onChange={(e) => setF({ ...f, plannedDate: e.target.value })} />
                <Button variant="primary" type="submit" loading={create.isPending}>{t('ops.add')}</Button>
              </form>
            </Card>
          )}
        </>
      )}
    </>
  );
}
