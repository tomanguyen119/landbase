import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, cx, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatFull } from '../../../design-system/charts';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions } from '../api';
import { AchievementCard } from './AchievementCard';
import {
  PERIOD_TYPES, planActions, useImportTargets, usePlanAction, useSavePlan, useTargetMetrics, useTargetPlan, useTargetPlans,
  type ImportResult, type PeriodType, type TargetLine, type TargetPlan,
} from './api';

const tone: Record<string, string> = { DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', APPROVED: 'bg-success-soft text-success',
  SUPERSEDED: 'bg-surface-2 text-ink-subtle', CANCELLED: 'bg-surface-2 text-ink-muted' };
const input = 'rounded border border-line bg-surface px-2 py-1.5 text-sm';
const placeholder: Record<PeriodType, string> = { MONTH: '2027-01', QUARTER: '2027-Q1', YEAR: '2027' };

/** Plans / targets (ADR-102): versioned, imported from Excel, approved through workflow TARGET_PLAN; only approved targets feed "vs target". */
export function TargetsPage() {
  const { t } = useTranslation();
  const canManage = useCan('rpt.target.manage');
  const list = useTargetPlans();
  const act = usePlanAction();
  const [openId, setOpenId] = useState<number | null>(null);
  const [creating, setCreating] = useState(false);
  return (
    <>
      <PageHeader title={t('targets.title')} actions={canManage && <Button variant="primary" onClick={() => { setCreating(true); setOpenId(null); }}>{t('targets.new')}</Button>} />
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('targets.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('targets.planCode')}</th><th>{t('targets.version')}</th><th>{t('targets.planTitle')}</th>
              <th>{t('targets.periodType')}</th><th className="text-right">{t('targets.lines')}</th><th /><th /></tr></thead>
            <tbody>
              {list.data.map((p) => (
                <tr key={p.id} className="border-t border-line align-top">
                  <td className="font-mono"><button className="text-primary underline" onClick={() => { setOpenId(p.id); setCreating(false); }}>{p.planCode}</button></td>
                  <td>v{p.versionNo}</td><td>{p.title}{p.statusReason && <div className="text-xs text-ink-muted">{p.statusReason}</div>}</td>
                  <td>{t(`targets.period.${p.periodType}`)}</td><td className="text-right tabular-nums">{p.lineCount}</td>
                  <td><span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[p.status])}>{t(`targets.planStatus.${p.status}`)}</span></td>
                  <td className="flex gap-1">
                    {planActions(p.status, canManage).map((a) => (
                      <Button key={a} variant={a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
                        const reason = a === 'cancel' ? window.prompt(t('targets.reasonAsk')) ?? '' : undefined;
                        if (a === 'cancel' && !reason?.trim()) return;
                        act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion, reason }, { onSuccess: (r) => { if (a === 'new-version') setOpenId(r.id); } });
                      }}>{t(`targets.act.${a}`)}</Button>
                    ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="mt-2 text-xs text-ink-muted">{t('targets.note')}</p>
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
  return (
    <Card className="mt-4" title={plan ? `${plan.planCode} v${plan.versionNo}` : t('targets.new')}>
      {save.isError && <div className="mb-2"><ErrorState error={save.error} /></div>}
      {imp.isError && <div className="mb-2"><ErrorState error={imp.error} /></div>}
      <div className="grid gap-2 sm:grid-cols-4">
        <input className={input} placeholder={t('targets.planCode')} aria-label={t('targets.planCode')} value={code} disabled={!!plan} onChange={(e) => setCode(e.target.value)} />
        <input className={input} placeholder={t('targets.planTitle')} aria-label={t('targets.planTitle')} value={title} disabled={!editable} onChange={(e) => setTitle(e.target.value)} />
        <select className={input} value={periodType} disabled={!!plan} aria-label={t('targets.periodType')} onChange={(e) => setPeriodType(e.target.value as PeriodType)}>
          {PERIOD_TYPES.map((p) => <option key={p} value={p}>{t(`targets.period.${p}`)}</option>)}
        </select>
        <input className={input} placeholder={t('targets.planNote')} aria-label={t('targets.planNote')} value={note} disabled={!editable} onChange={(e) => setNote(e.target.value)} />
      </div>
      <table className="mt-3 w-full text-sm">
        <thead><tr className="text-left text-ink-muted"><th>{t('targets.metric')}</th><th>{t('rpt.project')}</th><th>{t('targets.periodCol')}</th>
          <th className="text-right">{t('targets.value')}</th><th /></tr></thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i} className="border-t border-line">
              <td><select className={input} value={l.metricCode} disabled={!editable} aria-label={t('targets.metric')} onChange={(e) => setLine(i, { metricCode: e.target.value })}>
                <option value="">—</option>{(metrics.data ?? []).map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}</select></td>
              <td><select className={input} value={l.projectId ?? ''} disabled={!editable} aria-label={t('rpt.project')}
                onChange={(e) => setLine(i, { projectId: e.target.value ? Number(e.target.value) : null })}>
                <option value="">{t('targets.wholeEntity')}</option>
                {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode}</option>)}</select></td>
              <td><input className={cx(input, 'w-28')} value={l.period} placeholder={placeholder[periodType]} disabled={!editable} aria-label={t('targets.periodCol')}
                onChange={(e) => setLine(i, { period: e.target.value })} /></td>
              <td className="text-right">{editable
                ? <input className={cx(input, 'w-40 text-right')} inputMode="numeric" value={String(l.targetValue ?? '')} aria-label={t('targets.value')}
                    onChange={(e) => setLine(i, { targetValue: Number(e.target.value.replace(/[^\d]/g, '')) || 0 })} />
                : <span className="tabular-nums">{formatFull(l.targetValue, unitOf(l.metricCode))}</span>}</td>
              <td>{editable && <Button onClick={() => setLines((ls) => ls.filter((_, j) => j !== i))}>{t('targets.remove')}</Button>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {errors.length > 0 && (
        <ul className="mt-2 text-xs text-danger">{errors.slice(0, 20).map((e, i) => <li key={i}>{e.line > 0 ? `${t('targets.line')} ${e.line}: ` : ''}{e.message}</li>)}</ul>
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
      {editable && <p className="mt-2 text-xs text-ink-muted">{t('targets.importHint')}</p>}
    </Card>
  );
}
