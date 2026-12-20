import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading } from '../../../design-system';
import { BarChart, ChartFrame, formatCategory, formatFull, type CategoryData } from '../../../design-system/charts';
import { useProjectOptions } from '../api';
import { PERIOD_TYPES, useAchievement, useTargetMetrics, useTargetPlan, useTargetPlans, type Achievement, type PeriodType } from './api';
import { formatAchievement } from './TargetBadge';
import { DateField } from '../../../design-system/DateInput';

/** Actual vs plan per period as chart data (two series, same unit). */
export function achievementChart(a: Achievement, labels: { actual: string; plan: string }): CategoryData {
  return {
    categories: a.rows.map((r) => r.period),
    unit: a.unit === 'VND' ? 'VND' : 'NUMBER',
    series: [
      { key: 'actual', label: labels.actual, values: a.rows.map((r) => r.actual) },
      { key: 'plan', label: labels.plan, values: a.rows.map((r) => (r.comparison.status === 'OK' || r.comparison.status === 'NO_ACTUAL' ? r.comparison.target : null)) },
    ],
  };
}

/** Report Studio "vs target" (ADR-102): a dictionary metric period by period with its approved target, achievement and variance. */
export function AchievementCard() {
  const { t } = useTranslation();
  const metrics = useTargetMetrics();
  const projects = useProjectOptions();
  const [picked, setMetric] = useState('');
  // Open on something useful: the first metric the approved plan sets an entity-wide target for (else the first metric), over the current year,
  // so the card compares actual with plan before anyone touches the filters.
  const approved = useTargetPlans('APPROVED');
  const plan = useTargetPlan(approved.data?.[0]?.id ?? null);
  const planned = new Set(plan.data?.lines.filter((l) => l.projectId == null && l.departmentId == null).map((l) => l.metricCode));
  const metric = picked || (metrics.data?.find((m) => planned.has(m.code)) ?? metrics.data?.[0])?.code || '';
  const [periodType, setPeriodType] = useState<PeriodType>('MONTH');
  const year = new Date().getFullYear();
  const [from, setFrom] = useState(`${year}-01-01`);
  const [to, setTo] = useState(`${year}-12-31`);
  const [projectId, setProjectId] = useState<number | undefined>();
  const q = useAchievement({ metric: metric || undefined, periodType, from: from || undefined, to: to || undefined, projectId });
  const sel = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
  const unit = q.data?.unit === 'VND' ? 'VND' : 'NUMBER';
  return (
    <Card title={t('targets.achievementTitle')}>
      <div className="mb-3 flex flex-wrap items-end gap-3">
        <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('targets.metric')}</span>
          <select className={sel} value={metric} onChange={(e) => setMetric(e.target.value)} aria-label={t('targets.metric')}>
            <option value="">—</option>
            {(metrics.data ?? []).map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}
          </select></label>
        <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('targets.periodType')}</span>
          <select className={sel} value={periodType} onChange={(e) => setPeriodType(e.target.value as PeriodType)}>
            {PERIOD_TYPES.map((p) => <option key={p} value={p}>{t(`targets.period.${p}`)}</option>)}
          </select></label>
        <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('rpt.project')}</span>
          <select className={sel} value={projectId ?? ''} onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)}>
            <option value="">{t('targets.wholeEntity')}</option>
            {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>)}
          </select></label>
        <DateField label={t('rpt.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <DateField label={t('rpt.to')} value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      {!metric || !from || !to ? <EmptyState>{t('targets.pick')}</EmptyState> : q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <>
          <p className="mb-2 text-xs text-ink-subtle">{q.data.definition}</p>
          <div className="h-64"><ChartFrame><BarChart data={achievementChart(q.data, { actual: t('targets.actual'), plan: t('targets.plan') })} title={q.data.metricName} /></ChartFrame></div>
          <table className="mt-3 w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('targets.periodCol')}</th><th className="text-right">{t('targets.actual')}</th>
              <th className="text-right">{t('targets.plan')}</th><th className="text-right">{t('targets.achieved')}</th><th className="text-right">{t('targets.variance')}</th></tr></thead>
            <tbody>
              {[...q.data.rows.map((r) => ({ key: r.period, label: formatCategory(r.period), actual: r.actual, c: r.comparison })),
                { key: 'total', label: t('targets.total'), actual: q.data.totalActual, c: q.data.total }].map((r) => (
                <tr key={r.key} className={r.key === 'total' ? 'border-t-2 border-line font-semibold' : 'border-t border-line'}>
                  <td>{r.label}</td><td className="text-right tabular-nums">{formatFull(r.actual, unit)}</td>
                  {r.c.status === 'OK' ? (
                    <><td className="text-right tabular-nums">{formatFull(r.c.target, unit)}</td><td className="text-right tabular-nums">{formatAchievement(r.c.achievementPct)}</td>
                      <td className={`text-right tabular-nums ${(r.c.variance ?? 0) < 0 ? 'text-danger-fg' : (r.c.variance ?? 0) > 0 ? 'text-success-fg' : ''}`}>{(r.c.variance ?? 0) > 0 && '+'}{formatFull(r.c.variance, unit)}</td></>
                  ) : <td colSpan={3} className="text-right text-xs text-ink-subtle">{t(`targets.status.${r.c.status}`)}</td>}
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </Card>
  );
}
