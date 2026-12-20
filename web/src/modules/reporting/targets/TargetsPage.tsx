import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, Target } from 'lucide-react';
import { Badge, Button, Card, cx, DataTable, EmptyState, ErrorState, focusRing, Input, Loading, PageHeader, Select, useConfirm, type DataColumn, type Tone } from '../../../design-system';
import { formatNumber } from '../../../platform/format';
import { formatFull } from '../../../design-system/charts';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions } from '../api';
import { AchievementCard } from './AchievementCard';
import {
  PERIOD_TYPES, planActions, useImportTargets, usePlanAction, useSavePlan, useTargetMetrics, useTargetPlan, useTargetPlans,
  type ImportResult, type PeriodType, type TargetLine, type TargetPlan,
} from './api';

const tone: Record<string, Tone> = { DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'success', SUPERSEDED: 'neutral', CANCELLED: 'neutral' };
const placeholder: Record<PeriodType, string> = { MONTH: '2027-01', QUARTER: '2027-Q1', YEAR: '2027' };

/** Plans / targets (ADR-102): versioned, imported from Excel, approved through workflow TARGET_PLAN; only approved targets feed "vs target". */
export function TargetsPage() {
  const { t } = useTranslation();
  const canManage = useCan('rpt.target.manage');
  const list = useTargetPlans();
  const act = usePlanAction();
  const { prompt } = useConfirm();
  const [openId, setOpenId] = useState<number | null>(null);
  const [creating, setCreating] = useState(false);
  const open = (p: TargetPlan) => { setOpenId(p.id); setCreating(false); };
  const columns: DataColumn<TargetPlan>[] = [
    { key: 'code', header: t('targets.planCode'), value: (p) => p.planCode, cell: (p) => (
      <button type="button" className={cx('rounded-sm font-mono font-medium text-primary-dark hover:underline', focusRing)}
        onClick={(e) => { e.stopPropagation(); open(p); }}>{p.planCode}</button>
    ) },
    { key: 'ver', header: t('targets.version'), cell: (p) => <span className="num">v{p.versionNo}</span> },
    { key: 'title', header: t('targets.planTitle'), cell: (p) => <>{p.title}{p.statusReason && <div className="text-caption text-ink-muted">{p.statusReason}</div>}</> },
    { key: 'period', header: t('targets.periodType'), cell: (p) => t(`targets.period.${p.periodType}`) },
    { key: 'lines', header: t('targets.lines'), numeric: true, cell: (p) => formatNumber(p.lineCount) },
    { key: 'status', header: t('targets.statusCol'), cell: (p) => <Badge tone={tone[p.status] ?? 'neutral'} dot>{t(`targets.planStatus.${p.status}`)}</Badge> },
    { key: 'actions', header: <span className="sr-only">{t('targets.actionsCol')}</span>, headerLabel: t('targets.actionsCol'), cell: (p) => (
      <div className="flex flex-wrap gap-1" onClick={(e) => e.stopPropagation()}>
        {planActions(p.status, canManage).map((a) => (
          <Button key={a} size="sm" variant={a === 'submit' ? 'primary' : 'secondary'} loading={act.isPending} onClick={async () => {
            let reason: string | undefined;
            if (a === 'cancel') {
              const r = await prompt({ title: t('targets.act.cancel'), label: t('targets.reasonAsk'), tone: 'danger', confirmLabel: t('targets.act.cancel') });
              if (!r?.trim()) return;
              reason = r;
            }
            act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion, reason }, { onSuccess: (r) => { if (a === 'new-version') setOpenId(r.id); } });
          }}>{t(`targets.act.${a}`)}</Button>
        ))}
      </div>
    ) },
  ];
  return (
    <>
      <PageHeader title={t('targets.title')} description={t('targets.description')}
        actions={canManage && <Button variant="primary" onClick={() => { setCreating(true); setOpenId(null); }}><Plus className="h-4 w-4" aria-hidden />{t('targets.new')}</Button>} />
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('targets.note')}</p>}>
        <DataTable caption={t('targets.title')} columns={columns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending} error={list.error}
          onRetry={() => void list.refetch()} onRowClick={open} rowLabel={(p) => `${p.planCode} v${p.versionNo}`} selectedKey={openId}
          empty={<EmptyState size="sm" icon={<Target />}>{t('targets.empty')}</EmptyState>} />
      </Card>
      {(creating || openId !== null) && <PlanEditor key={openId ?? 'new'} id={openId} canManage={canManage} onSaved={(p) => { setCreating(false); setOpenId(p.id); }} />}
      <div className="mt-4"><AchievementCard /></div>
    </>
  );
}

function PlanEditor({ id, canManage, onSaved }: { id: number | null; canManage: boolean; onSaved: (p: TargetPlan) => void }) {
  const q = useTargetPlan(id);
  if (id !== null && q.isPending) return <Card className="mt-4"><Loading /></Card>;
  if (id !== null && q.isError) return <Card className="mt-4"><ErrorState error={q.error} /></Card>;
  return <PlanForm plan={id !== null ? q.data ?? null : null} canManage={canManage} onSaved={onSaved} />;
}

function PlanForm({ plan, canManage, onSaved }: { plan: TargetPlan | null; canManage: boolean; onSaved: (p: TargetPlan) => void }) {
  const { t } = useTranslation();
  const metrics = useTargetMetrics();
  const projects = useProjectOptions();
  const save = useSavePlan();
  const imp = useImportTargets();
  const fileRef = useRef<HTMLInputElement>(null);
  const editable = canManage && (!plan || plan.status === 'DRAFT');
  const [code, setCode] = useState(plan?.planCode ?? '');
  const [title, setTitle] = useState(plan?.title ?? '');
  const [periodType, setPeriodType] = useState<PeriodType>(plan?.periodType ?? 'MONTH');
  const [note, setNote] = useState(plan?.note ?? '');
  const [lines, setLines] = useState<TargetLine[]>(plan?.lines ?? []);
  const [errors, setErrors] = useState<ImportResult['errors']>([]);
  const setLine = (i: number, patch: Partial<TargetLine>) => setLines((ls) => ls.map((l, j) => (j === i ? { ...l, ...patch } : l)));
  const unitOf = (code: string) => (metrics.data?.find((m) => m.code === code)?.unit === 'VND' ? 'VND' : 'NUMBER');
  const lineColumns: DataColumn<{ l: TargetLine; i: number }>[] = [
    { key: 'metric', header: t('targets.metric'), cell: ({ l, i }) => (
      <Select label={t('targets.metric')} hideLabel className="min-w-44" value={l.metricCode} disabled={!editable} placeholder="—"
        options={(metrics.data ?? []).map((m) => ({ value: m.code, label: m.name }))} onChange={(e) => setLine(i, { metricCode: e.target.value })} />
    ) },
    { key: 'project', header: t('rpt.project'), cell: ({ l, i }) => (
      <Select label={t('rpt.project')} hideLabel className="min-w-36" value={l.projectId ?? ''} disabled={!editable} placeholder={t('targets.wholeEntity')}
        options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: p.projectCode }))}
        onChange={(e) => setLine(i, { projectId: e.target.value ? Number(e.target.value) : null })} />
    ) },
    { key: 'period', header: t('targets.periodCol'), cell: ({ l, i }) => (
      <Input label={t('targets.periodCol')} hideLabel className="w-28" value={l.period} placeholder={placeholder[periodType]} disabled={!editable}
        onChange={(e) => setLine(i, { period: e.target.value })} />
    ) },
    { key: 'value', header: t('targets.value'), numeric: true, cell: ({ l, i }) => editable
      ? <Input label={t('targets.value')} hideLabel numeric className="ml-auto w-40" inputMode="numeric" value={String(l.targetValue ?? '')}
          onChange={(e) => setLine(i, { targetValue: Number(e.target.value.replace(/[^\d]/g, '')) || 0 })} />
      : <span>{formatFull(l.targetValue, unitOf(l.metricCode))}</span> },
    { key: 'rm', header: <span className="sr-only">{t('targets.remove')}</span>, headerLabel: t('targets.remove'), cell: ({ i }) => editable
      && <Button size="sm" variant="ghost" onClick={() => setLines((ls) => ls.filter((_, j) => j !== i))}>{t('targets.remove')}</Button> },
  ];
  return (
    <Card className="mt-4" title={plan ? `${plan.planCode} v${plan.versionNo}` : t('targets.new')}>
      {save.isError && <div className="mb-2"><ErrorState error={save.error} /></div>}
      {imp.isError && <div className="mb-2"><ErrorState error={imp.error} /></div>}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Input label={t('targets.planCode')} placeholder={t('targets.planCode')} value={code} disabled={!!plan} onChange={(e) => setCode(e.target.value)} />
        <Input label={t('targets.planTitle')} placeholder={t('targets.planTitle')} value={title} disabled={!editable} onChange={(e) => setTitle(e.target.value)} />
        <Select label={t('targets.periodType')} value={periodType} disabled={!!plan} onChange={(e) => setPeriodType(e.target.value as PeriodType)}
          options={PERIOD_TYPES.map((p) => ({ value: p, label: t(`targets.period.${p}`) }))} />
        <Input label={t('targets.planNote')} placeholder={t('targets.planNote')} value={note} disabled={!editable} onChange={(e) => setNote(e.target.value)} />
      </div>
      <div className="mt-4 overflow-hidden rounded-md border border-line">
        <DataTable caption={t('targets.linesCaption')} columns={lineColumns} rows={lines.map((l, i) => ({ l, i }))} rowKey={(r) => r.i} density="compact"
          empty={<EmptyState size="sm">{t('targets.noLines')}</EmptyState>} />
      </div>
      {errors.length > 0 && (
        <ul className="mt-2 text-caption text-danger-fg" role="alert">{errors.slice(0, 20).map((e, i) => <li key={i}>{e.line > 0 ? `${t('targets.line')} ${e.line}: ` : ''}{e.message}</li>)}</ul>
      )}
      {editable && (
        <div className="mt-3 flex flex-wrap gap-2">
          <Button onClick={() => setLines((ls) => [...ls, { metricCode: '', projectId: null, departmentId: null, agencyPartnerId: null, period: '', targetValue: 0 }])}>
            {t('targets.addLine')}</Button>
          <input ref={fileRef} type="file" accept=".xlsx,.csv" className="hidden" onChange={(e) => {
            const file = e.target.files?.[0];
            if (!file) return;
            imp.mutate({ file, periodType }, { onSuccess: (r) => { setLines((ls) => [...ls, ...r.lines]); setErrors(r.errors); } });
            e.target.value = '';
          }} />
          <Button loading={imp.isPending} onClick={() => fileRef.current?.click()}>{t('targets.import')}</Button>
          <Button variant="primary" loading={save.isPending} onClick={() => save.mutate({ id: plan?.id, body: { planCode: code, title, periodType, note: note || null,
            lines: lines.map(({ metricCode, projectId, departmentId, agencyPartnerId, period, targetValue }) => ({ metricCode, projectId, departmentId, agencyPartnerId, period, targetValue })),
            rowVersion: plan?.rowVersion } }, { onSuccess: onSaved })}>{t('targets.save')}</Button>
        </div>
      )}
      {editable && <p className="mt-2 text-caption text-ink-muted">{t('targets.importHint')}</p>}
    </Card>
  );
}
