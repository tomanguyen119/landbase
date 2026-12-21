import { HardHat, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  Badge, Button, Card, DataTable, DatePicker, Dialog, EmptyState, ErrorState, Input, PageHeader, Select, useConfirm, useToast, type DataColumn, type Tone,
} from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DocumentPicker } from '../../../platform/pickers';
import { useAuthStore } from '../../../platform/auth/authStore';
import { MilestoneMapsCard } from '../components/MilestoneMapsCard';
import { milestoneActions, useCreateMilestone, useMilestoneAction, useMilestones, useProjectOptions, type Milestone, type MilestoneAction } from '../api';

const tone: Record<string, Tone> = { PLANNED: 'neutral', REPORTED: 'warning', CONFIRMED: 'success', CANCELLED: 'neutral' };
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
  const { confirm, prompt } = useConfirm();
  const toast = useToast();
  const [reporting, setReporting] = useState<Milestone | null>(null);
  const [adding, setAdding] = useState(false);
  const done = (m: Milestone, action: MilestoneAction) => toast.show({ tone: 'success', title: t(`ops.toast.${action}`, { code: m.milestoneCode }) });

  const run = async (m: Milestone, action: MilestoneAction) => {
    if (action === 'report') { setReporting(m); return; }
    if (action === 'correct') {
      // LD-026: a new milestone with the same code naming the confirmed one; reported and confirmed again by two people.
      const why = (await prompt({ title: t('ld026.correctTitle', { code: m.milestoneCode }), label: t('ops.reasonAsk'), required: true,
        confirmLabel: t('ops.act.correct') })) ?? '';
      if (why.trim()) create.mutate({ projectId: m.projectId, subdivisionId: m.subdivisionId, milestoneCode: m.milestoneCode,
        milestoneName: t('ld026.correctionName', { name: m.milestoneName }), correctsMilestoneId: m.id, correctionReason: why },
      { onSuccess: () => toast.show({ tone: 'success', title: t('ops.toast.correct', { code: m.milestoneCode }) }) });
      return;
    }
    if (action === 'confirm') {
      if (await confirm({ title: t('ops.confirmAsk', { code: m.milestoneCode }), confirmLabel: t('ops.act.confirm') }))
        act.mutate({ id: m.id, action, rowVersion: m.rowVersion }, { onSuccess: () => done(m, action) });
      return;
    }
    const reason = (await prompt({ title: t(`ops.reasonTitle.${action}`, { code: m.milestoneCode }), label: t('ops.reasonAsk'), required: true,
      tone: action === 'cancel' ? 'danger' : 'default', confirmLabel: t(`ops.act.${action}`) })) ?? '';
    if (reason.trim()) act.mutate({ id: m.id, action, rowVersion: m.rowVersion, reason }, { onSuccess: () => done(m, action) });
  };

  const columns: DataColumn<Milestone>[] = [
    { key: 'code', header: t('ops.code'), sortable: true, value: (m) => m.milestoneCode, cell: (m) => <span className="font-mono">{m.milestoneCode}</span> },
    { key: 'name', header: t('ops.name'), sortable: true, value: (m) => m.milestoneName,
      cell: (m) => <>{m.milestoneName}{m.statusReason && <div className="text-caption text-ink-muted">{t('ops.reason')}: {m.statusReason}</div>}
        {m.correctsMilestoneId && <div className="text-caption text-ink-muted">{t('ld026.corrects', { id: m.correctsMilestoneId, reason: m.correctionReason ?? '' })}</div>}</> },
    { key: 'planned', header: t('ops.planned'), numeric: true, sortable: true, value: (m) => m.plannedDate, cell: (m) => (m.plannedDate ? formatDate(m.plannedDate) : '–') },
    { key: 'reached', header: t('ops.reached'), numeric: true, sortable: true, value: (m) => m.reachedDate,
      cell: (m) => <>{m.reachedDate ? formatDate(m.reachedDate) : '–'}{m.evidenceDocumentId && <div className="text-caption text-ink-muted">{t('ops.evidence')} #{m.evidenceDocumentId}</div>}</> },
    { key: 'dated', header: t('ops.dated'), numeric: true, value: (m) => (m.status === 'CONFIRMED' ? m.installmentsDated : null),
      cell: (m) => (m.status === 'CONFIRMED' ? m.installmentsDated : '') },
    { key: 'units', header: t('ld026.unitsUpdated'), numeric: true, value: (m) => (m.status === 'CONFIRMED' ? m.unitsUpdated ?? 0 : null),
      cell: (m) => (m.status === 'CONFIRMED' ? m.unitsUpdated ?? 0 : '') },
    { key: 'status', header: t('ops.statusCol'), sortable: true, value: (m) => m.status,
      cell: (m) => <Badge dot tone={tone[m.status] ?? 'neutral'}>{t(`ops.status.${m.status}`)}</Badge> },
    { key: 'actions', header: <span className="sr-only">{t('ops.actions')}</span>, headerLabel: t('ops.actions'),
      cell: (m) => (
        <div className="flex flex-wrap gap-1">
          {milestoneActions(m, me, can).map((a) => (
            <Button key={a} size="sm" variant={a === 'confirm' ? 'primary' : 'secondary'} loading={act.isPending} onClick={() => void run(m, a)}>{t(`ops.act.${a}`)}</Button>
          ))}
        </div>
      ) },
  ];

  return (
    <>
      <PageHeader title={t('ops.title')} description={t('ops.description')}
        actions={can.manage && projectId ? <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setAdding(true)}>{t('ops.new')}</Button> : undefined}
        toolbar={(
          <Select hideLabel label={t('ops.project')} className="w-full sm:w-96" value={projectId ? String(projectId) : ''} placeholder={t('ops.chooseProject')}
            options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))}
            onChange={(e) => setSp(e.target.value ? { projectId: e.target.value } : {})} />
        )} />
      {[act, create].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {!projectId ? <Card><EmptyState icon={<HardHat />} title={t('ops.chooseProject')} description={t('ops.note')} /></Card> : (
        <Card padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('ops.note')}</p>}>
          <DataTable caption={t('ops.title')} columns={columns} rows={list.data ?? []} rowKey={(m) => m.id} loading={list.isPending}
            error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('ops.none')} />
        </Card>
      )}
      {projectId && <div className="mt-4"><MilestoneMapsCard projectId={projectId} canManage={can.manage} /></div>}
      {reporting && (
        <ReportDialog milestone={reporting} busy={act.isPending} onClose={() => setReporting(null)}
          onSubmit={(reachedDate, doc) => act.mutate({ id: reporting.id, action: 'report', rowVersion: reporting.rowVersion, reachedDate, evidenceDocumentId: doc },
            { onSuccess: () => { done(reporting, 'report'); setReporting(null); } })} />
      )}
      {adding && projectId && (
        <NewMilestoneDialog busy={create.isPending} onClose={() => setAdding(false)}
          onSubmit={(f) => create.mutate({ projectId, milestoneCode: f.milestoneCode, milestoneName: f.milestoneName, plannedDate: f.plannedDate || undefined },
            { onSuccess: () => { toast.show({ tone: 'success', title: t('ops.toast.created', { code: f.milestoneCode }) }); setAdding(false); } })} />
      )}
    </>
  );
}

/** "Báo cáo đạt": reached date + acceptance record (the same two values the browser prompts asked for; both required). */
function ReportDialog({ milestone, busy, onClose, onSubmit }: { milestone: Milestone; busy: boolean; onClose: () => void; onSubmit: (date: string, doc: number) => void }) {
  const { t } = useTranslation();
  const [date, setDate] = useState(today());
  const [doc, setDoc] = useState<number | null>(null);
  return (
    <Dialog open title={t('ops.reportTitle', { code: milestone.milestoneCode })} description={milestone.milestoneName} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (date && doc) onSubmit(date, doc); }}>
        <DatePicker label={t('ops.reached')} value={date} onChange={setDate} required />
        <DocumentPicker label={t('ops.evidenceLabel')} required value={doc} onChange={setDoc} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" disabled={!date || !doc} loading={busy}>{t('ops.act.report')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

type NewForm = { milestoneCode: string; milestoneName: string; plannedDate: string };
function NewMilestoneDialog({ busy, onClose, onSubmit }: { busy: boolean; onClose: () => void; onSubmit: (f: NewForm) => void }) {
  const { t } = useTranslation();
  const [f, setF] = useState<NewForm>({ milestoneCode: '', milestoneName: '', plannedDate: '' });
  return (
    <Dialog open title={t('ops.new')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); onSubmit(f); }}>
        <Input label={t('ops.code')} className="[&_input]:font-mono" value={f.milestoneCode} required onChange={(e) => setF({ ...f, milestoneCode: e.target.value })} />
        <Input label={t('ops.name')} value={f.milestoneName} required onChange={(e) => setF({ ...f, milestoneName: e.target.value })} />
        <DatePicker label={t('ops.planned')} value={f.plannedDate} onChange={(v) => setF({ ...f, plannedDate: v })} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={busy}>{t('ops.add')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
