import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading } from '../../design-system';
import { formatCompact } from '../../design-system/charts';
import { formatDate } from '../../platform/format';
import { formatKpi, KPI_GROUPS, useDashboard, useProjectOptions } from './api';
import { TargetBadge } from './targets/TargetBadge';
import { DateField } from '../../design-system/DateInput';

/** ADR-025: read-only KPI cards; every number is one defined metric, hidden (not zeroed) when its source permission is missing. */
export function DashboardPanel({ canViewProjects }: { canViewProjects: boolean }) {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | undefined>();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const projects = useProjectOptions(canViewProjects);
  const q = useDashboard({ projectId, from: from || undefined, to: to || undefined });
  return (
    <Card title={t('rpt.title')}>
      <div className="mb-4 flex flex-wrap items-end gap-3">
        {canViewProjects && (
          <label className="text-sm">
            <span className="mb-1 block text-ink-muted">{t('rpt.project')}</span>
            <select className="rounded border border-line px-2 py-1.5 text-sm" value={projectId ?? ''}
              onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : undefined)}>
              <option value="">{t('rpt.allProjects')}</option>
              {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>)}
            </select>
          </label>
        )}
        <DateField label={t('rpt.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <DateField label={t('rpt.to')} value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      {q.isLoading && <Loading />}
      {q.error && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
      {q.data && (
        <>
          <p className="mb-3 text-xs text-ink-subtle">{t('rpt.period', { from: formatDate(q.data.from), to: formatDate(q.data.to), asOf: formatDate(q.data.asOf) })}</p>
          {q.data.kpis.length === 0 && <EmptyState>{t('rpt.none')}</EmptyState>}
          {KPI_GROUPS.map((g) => {
            const ks = q.data.kpis.filter((k) => k.group === g);
            if (ks.length === 0) return null;
            return (
              <section key={g} className="mb-4">
                <h3 className="mb-2 text-sm font-semibold">{t(`rpt.group.${g}`)}</h3>
                <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-4">
                  {ks.map((k) => (
                    <div key={k.code} className="min-w-0 rounded border border-line p-3" title={k.definition} data-testid={`kpi-${k.code}`}>
                      <div className="text-xs text-ink-muted">{k.name}</div>
                      {/* phones: money in the compact form ("104 tỷ ₫") so a two-column tile never overflows; the exact figure from sm up and on hover */}
                      <div className="mt-1 text-lg font-semibold tabular-nums" title={formatKpi(k)}>
                        {k.unit === 'VND' && k.value !== null
                          ? <><span className="sm:hidden">{formatCompact(k.value, 'VND', true)}</span><span className="hidden break-words sm:inline">{formatKpi(k)}</span></>
                          : formatKpi(k)}
                      </div>
                      <div className="text-[11px] text-ink-subtle">{t(`rpt.time.${k.timeKind}`)}</div>
                      <TargetBadge target={k.target} unit={k.unit === 'VND' ? 'VND' : 'NUMBER'} />
                    </div>
                  ))}
                </div>
              </section>
            );
          })}
          {q.data.hiddenCount > 0 && <p className="text-xs text-ink-subtle">{t('rpt.hidden', { count: q.data.hiddenCount })}</p>}
        </>
      )}
    </Card>
  );
}
