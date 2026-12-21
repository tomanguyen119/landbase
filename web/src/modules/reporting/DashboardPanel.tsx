import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, DatePicker, EmptyState, ErrorState, FilterBar, Select, Skeleton } from '../../design-system';
import { formatCompact } from '../../design-system/charts/format';
import { formatDate } from '../../platform/format';
import { formatKpi, KPI_GROUPS, useDashboard, useProjectOptions } from './api';
import { TargetBadge } from './targets/TargetBadge';

/** ADR-025: read-only KPI cards; every number is one defined metric, hidden (not zeroed) when its source permission is missing. */
export function DashboardPanel({ canViewProjects }: { canViewProjects: boolean }) {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | undefined>();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const projects = useProjectOptions(canViewProjects);
  const q = useDashboard({ projectId, from: from || undefined, to: to || undefined });
  return (
    <Card title={t('rpt.title')} description={t('rpt.description')}>
      <FilterBar className="mb-4" active={[
        ...(projectId !== undefined ? [{ key: 'p', label: projects.data?.items.find((p) => p.id === projectId)?.projectCode ?? `#${projectId}`, onRemove: () => setProjectId(undefined) }] : []),
        ...(from ? [{ key: 'f', label: `${t('rpt.from')}: ${formatDate(from)}`, onRemove: () => setFrom('') }] : []),
        ...(to ? [{ key: 't', label: `${t('rpt.to')}: ${formatDate(to)}`, onRemove: () => setTo('') }] : []),
      ]} onClearAll={projectId !== undefined || from || to ? () => { setProjectId(undefined); setFrom(''); setTo(''); } : undefined}>
        <div className="flex w-full flex-wrap items-end gap-3">
          {canViewProjects && (
            <Select label={t('rpt.project')} className="w-full sm:w-72" value={projectId ?? ''} placeholder={t('rpt.allProjects')}
              options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))}
              onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)} />
          )}
          <DatePicker label={t('rpt.from')} hint="" className="w-full min-[420px]:w-44" value={from} onChange={setFrom} />
          <DatePicker label={t('rpt.to')} hint="" className="w-full min-[420px]:w-44" value={to} onChange={setTo} />
        </div>
      </FilterBar>
      {q.isLoading && <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-3 xl:grid-cols-4">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-20" />)}</div>}
      {q.error && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
      {q.data && (
        <>
          <p className="num mb-3 text-footnote text-ink-subtle">{t('rpt.period', { from: formatDate(q.data.from), to: formatDate(q.data.to), asOf: formatDate(q.data.asOf) })}</p>
          {q.data.kpis.length === 0 && <EmptyState>{t('rpt.none')}</EmptyState>}
          {KPI_GROUPS.map((g) => {
            const ks = q.data.kpis.filter((k) => k.group === g);
            if (ks.length === 0) return null;
            return (
              <section key={g} className="mb-5 last:mb-0">
                <h3 className="mb-2 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t(`rpt.group.${g}`)}</h3>
                <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-3 xl:grid-cols-4">
                  {ks.map((k) => (
                    <div key={k.code} className="flex min-w-0 flex-col gap-0.5 rounded-md border border-line bg-surface p-3 transition-colors hover:border-line-strong"
                      title={k.definition} data-testid={`kpi-${k.code}`}>
                      <div className="truncate text-caption text-ink-muted">{k.name}</div>
                      {/* phones: money in the compact form ("104 tỷ ₫") so a two-column tile never overflows; the exact figure from sm up and on hover */}
                      <div className="num truncate text-headline text-ink" title={formatKpi(k)}>
                        {k.unit === 'VND' && k.value !== null
                          ? <><span className="sm:hidden">{formatCompact(k.value, 'VND', true)}</span><span className="hidden sm:inline">{formatKpi(k)}</span></>
                          : formatKpi(k)}
                      </div>
                      <div className="text-footnote text-ink-subtle">{t(`rpt.time.${k.timeKind}`)}</div>
                      <TargetBadge target={k.target} unit={k.unit === 'VND' ? 'VND' : 'NUMBER'} />
                    </div>
                  ))}
                </div>
              </section>
            );
          })}
          {q.data.hiddenCount > 0 && <p className="text-caption text-ink-subtle">{t('rpt.hidden', { count: q.data.hiddenCount })}</p>}
        </>
      )}
    </Card>
  );
}
