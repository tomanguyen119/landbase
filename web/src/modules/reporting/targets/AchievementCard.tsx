import { Target } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, DataTable, DatePicker, EmptyState, ErrorState, FilterBar, Loading, Select, type DataColumn } from '../../../design-system';
import { BarChart, ChartFrame, formatCategory, formatFull, type CategoryData } from '../../../design-system/charts';
import { useProjectOptions } from '../api';
import { PERIOD_TYPES, useAchievement, useTargetMetrics, useTargetPlan, useTargetPlans, type Achievement, type PeriodType } from './api';
import { formatAchievement } from './TargetBadge';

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
  const unit = q.data?.unit === 'VND' ? 'VND' : 'NUMBER';
  type Row = { key: string; label: string; actual: number | null; c: Achievement['total'] };
  const rows: Row[] = q.data ? [...q.data.rows.map((r) => ({ key: r.period, label: formatCategory(r.period), actual: r.actual, c: r.comparison })),
    { key: 'total', label: t('targets.total'), actual: q.data.totalActual, c: q.data.total }] : [];
  const strong = (r: Row, v: ReactNode) => (r.key === 'total' ? <strong className="font-semibold">{v}</strong> : v);
  const columns: DataColumn<Row>[] = [
    { key: 'p', header: t('targets.periodCol'), cell: (r) => strong(r, <span className="num">{r.label}</span>) },
    { key: 'a', header: t('targets.actual'), numeric: true, cell: (r) => strong(r, formatFull(r.actual, unit)) },
    { key: 'pl', header: t('targets.plan'), numeric: true, cell: (r) => r.c.status === 'OK' ? strong(r, formatFull(r.c.target, unit))
      : <span className="text-caption text-ink-subtle">{t(`targets.status.${r.c.status}`)}</span> },
    { key: 'ac', header: t('targets.achieved'), numeric: true, cell: (r) => r.c.status === 'OK' ? strong(r, formatAchievement(r.c.achievementPct)) : '' },
    // variance signed and toned (over plan / under plan), never colour alone: the sign carries it (ui-polish 2026-12)
    { key: 'v', header: t('targets.variance'), numeric: true, cell: (r) => r.c.status === 'OK' ? strong(r,
      <span className={(r.c.variance ?? 0) < 0 ? 'text-danger-fg' : (r.c.variance ?? 0) > 0 ? 'text-success-fg' : undefined}>
        {(r.c.variance ?? 0) > 0 && '+'}{formatFull(r.c.variance, unit)}</span>) : '' },
  ];
  return (
    <Card title={t('targets.achievementTitle')} description={t('targets.achievementDescription')}>
      <FilterBar className="mb-4">
        <div className="flex w-full flex-wrap items-end gap-3">
          <Select label={t('targets.metric')} className="w-full sm:w-64" value={metric} onChange={(e) => setMetric(e.target.value)} placeholder="—"
            options={(metrics.data ?? []).map((m) => ({ value: m.code, label: m.name }))} />
          <Select label={t('targets.periodType')} className="w-full min-[420px]:w-36" value={periodType} onChange={(e) => setPeriodType(e.target.value as PeriodType)}
            options={PERIOD_TYPES.map((p) => ({ value: p, label: t(`targets.period.${p}`) }))} />
          <Select label={t('rpt.project')} className="w-full sm:w-64" value={projectId ?? ''} placeholder={t('targets.wholeEntity')}
            onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)}
            options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
          <DatePicker label={t('rpt.from')} hint="" className="w-full min-[420px]:w-44" value={from} onChange={setFrom} />
          <DatePicker label={t('rpt.to')} hint="" className="w-full min-[420px]:w-44" value={to} onChange={setTo} />
        </div>
      </FilterBar>
      {!metric || !from || !to ? <EmptyState icon={<Target />}>{t('targets.pick')}</EmptyState> : q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <div className="flex flex-col gap-4">
          <p className="text-caption text-ink-muted">{q.data.definition}</p>
          <div className="h-64"><ChartFrame><BarChart data={achievementChart(q.data, { actual: t('targets.actual'), plan: t('targets.plan') })} title={q.data.metricName} /></ChartFrame></div>
          <div className="overflow-hidden rounded-md border border-line">
            <DataTable caption={q.data.metricName} columns={columns} rows={rows} rowKey={(r) => r.key} density="compact" />
          </div>
        </div>
      )}
    </Card>
  );
}
