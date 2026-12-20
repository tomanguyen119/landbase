import { Building2, ExternalLink, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { EmptyState, ErrorState, Loading, PageHeader, cx } from '../../../design-system';
import { InventoryGrid } from '../../../domain-ui/InventoryGrid';
import { DIMENSIONS, dimensionIcon, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber } from '../../../platform/format';
import { pivotSummary, useInventoryGrid, useInventorySummary, useProjectOptions, useProperty, useSubdivisionOptions } from '../api';

function SummaryTable({ projectId, dimension }: { projectId: number; dimension: string }) {
  const { t } = useTranslation();
  const q = useInventorySummary(projectId, dimension);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = pivotSummary(q.data);
  if (p.rows.length === 0) return <EmptyState>{t('property.emptyGrid')}</EmptyState>;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <thead><tr className="border-b border-line text-left text-ink-muted">
          <th className="py-1 pr-2">{t('property.subdivision')}</th><th className="py-1 pr-2">{t('property.type')}</th>
          {p.statuses.map((s) => <th key={s} className="py-1 pr-2"><StatusBadge dimension={dimension} code={s} compact /></th>)}
          <th className="py-1 text-right">{t('property.summaryTotal')}</th>
        </tr></thead>
        <tbody>
          {p.rows.map((r) => (
            <tr key={r.key} className="border-b border-line">
              <td className="py-1 pr-2">{r.subdivisionCode}</td><td className="py-1 pr-2">{r.propertyTypeCode}</td>
              {p.statuses.map((s) => <td key={s} className="py-1 pr-2 tabular-nums">{r.counts[s] ? formatNumber(r.counts[s]) : '—'}</td>)}
              <td className="py-1 text-right font-medium tabular-nums">{formatNumber(r.total)}</td>
            </tr>
          ))}
          <tr className="font-medium">
            <td className="py-1 pr-2" colSpan={2}>{t('property.summaryTotal')}</td>
            {p.statuses.map((s) => <td key={s} className="py-1 pr-2 tabular-nums">{formatNumber(p.totals[s] ?? 0)}</td>)}
            <td className="py-1 text-right tabular-nums">{formatNumber(p.total)}</td>
          </tr>
        </tbody>
      </table>
    </div>
  );
}

const select = 'h-9 rounded-lg border border-line-strong bg-surface px-3 text-sm';

function PropertyPanel({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useProperty(id);
  return (
    <aside aria-label={t('property.detail')} className="lb-card w-full shrink-0 self-start rounded-xl border border-line bg-surface p-5 lg:sticky lg:top-20 lg:w-80">
      <div className="mb-3 flex items-center justify-between">
        <h2 className="font-semibold">{q.data?.propertyCode ?? '…'}</h2>
        <button aria-label={t('app.close')} onClick={onClose} className="rounded p-1 text-ink-muted hover:bg-surface-2">
          <X className="h-4 w-4" aria-hidden />
        </button>
      </div>
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} />
      ) : (
        <div className="flex flex-col gap-3 text-sm">
          <div className="text-ink-muted">
            {q.data.propertyTypeCode} · {formatArea(q.data.netAreaM2)}
            {q.data.bedrooms !== null && ` · ${q.data.bedrooms} PN`}
            {q.data.direction && ` · ${q.data.direction}`}
          </div>
          {q.data.lockReason && (
            <div className="rounded-md bg-surface-2 p-2 text-xs">
              {t('property.lockReason')}: {q.data.lockReason}
            </div>
          )}
          <PropertyStatusStrip statuses={q.data.statuses} compact />
          <Link to={`/app/properties/${id}`} className="inline-flex items-center gap-1 text-primary hover:underline">
            {t('property.openDetail')}
            <ExternalLink className="h-3.5 w-3.5" aria-hidden />
          </Link>
        </div>
      )}
    </aside>
  );
}

export function InventoryPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const param = useParams().projectId;
  const projectId = param ? Number(param) : null;
  const [subdivisionId, setSubdivisionId] = useState<number | null>(null);
  const [lens, setLens] = useState<string>('SALES');
  const [selected, setSelected] = useState<number | null>(null);
  const [view, setView] = useState<'grid' | 'summary'>('grid');
  const projects = useProjectOptions();
  const subdivisions = useSubdivisionOptions(projectId);
  const grid = useInventoryGrid(projectId, subdivisionId, lens);
  const { data: catalog } = useStatusCatalog();
  const total = grid.data ? Object.values(grid.data.counts).reduce((a, b) => a + b, 0) : 0;
  const dimStatuses = catalog?.dimensions.find((d) => d.code === lens)?.statuses ?? [];

  return (
    <>
      <PageHeader title={t('property.inventory')} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <label className="flex items-center gap-2 text-sm">
          <span className="sr-only">{t('property.chooseProject')}</span>
          <select
            className={select}
            value={projectId ?? ''}
            onChange={(e) => {
              setSubdivisionId(null);
              setSelected(null);
              nav(e.target.value ? `/app/inventory/${e.target.value}` : '/app/inventory');
            }}
          >
            <option value="">{t('property.chooseProject')}</option>
            {projects.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.projectCode} · {p.projectName}
              </option>
            ))}
          </select>
        </label>
        {projectId !== null && (
          <select className={select} aria-label={t('project.subdivisions')} value={subdivisionId ?? ''} onChange={(e) => setSubdivisionId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">{t('property.allSubdivisions')}</option>
            {subdivisions.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {s.subdivisionCode} · {s.subdivisionName}
              </option>
            ))}
          </select>
        )}
      </div>

      {projectId === null ? (
        projects.isError ? <ErrorState error={projects.error} /> : (
          <div className="rounded-xl border border-dashed border-line-strong bg-surface/60">
            <EmptyState icon={Building2} title={t('property.chooseProject')}>{t('property.chooseProjectHint')}</EmptyState>
          </div>
        )
      ) : (
        <>
          <div role="tablist" aria-label={t('property.colorBy')}
            className="lb-scroll -mx-4 mb-4 flex items-center gap-1 overflow-x-auto px-4 pb-1 sm:mx-0 sm:flex-wrap sm:overflow-visible sm:px-0 sm:pb-0">
            <span className="mr-3 inline-flex shrink-0 rounded-lg border border-line bg-surface-2 p-0.5">
              {(['grid', 'summary'] as const).map((v) => (
                <button key={v} aria-pressed={view === v} onClick={() => setView(v)}
                  className={cx('rounded-md px-3 py-1 text-sm transition-colors duration-150', view === v ? 'bg-surface font-medium text-ink shadow-sm' : 'text-ink-muted hover:text-ink')}>
                  {t(`property.view.${v}`)}
                </button>
              ))}
            </span>
            <span className="mr-1 shrink-0 whitespace-nowrap text-xs font-medium text-ink-subtle">{t('property.colorBy')}</span>
            {DIMENSIONS.map((d) => {
              const Icon = dimensionIcon[d];
              return (
                <button
                  key={d}
                  role="tab"
                  aria-selected={lens === d}
                  onClick={() => setLens(d)}
                  className={cx('inline-flex shrink-0 items-center gap-1.5 whitespace-nowrap rounded-full px-3 py-1 text-sm transition-colors duration-150', lens === d ? 'bg-primary font-medium text-white dark:text-navy' : 'text-ink-muted hover:bg-surface-2 hover:text-ink')}
                >
                  <Icon className="h-3.5 w-3.5" aria-hidden />
                  {catalog?.dimensions.find((x) => x.code === d)?.name ?? d}
                </button>
              );
            })}
          </div>

          {view === 'summary' ? <SummaryTable projectId={projectId} dimension={lens} /> : (<>
          {grid.data && (
            <div aria-label={t('property.legend')} className="mb-3 flex flex-wrap items-center gap-2">
              {dimStatuses
                .filter((s) => (grid.data.counts[s.code] ?? 0) > 0)
                .map((s) => (
                  <span key={s.code} className="inline-flex items-center gap-1.5 rounded-full border border-line bg-surface py-0.5 pl-0.5 pr-2.5 text-xs">
                    <StatusBadge dimension={lens} code={s.code} />
                    <span className="font-semibold tabular-nums text-ink">{formatNumber(grid.data.counts[s.code])}</span>
                  </span>
                ))}
              <span className="ml-auto text-sm text-ink-muted">{t('property.total', { count: total })}</span>
            </div>
          )}

          <div className="flex flex-col gap-4 lg:flex-row">
            <div className="min-w-0 flex-1">
              {grid.isPending ? (
                <Loading />
              ) : grid.isError ? (
                <ErrorState error={grid.error} onRetry={() => void grid.refetch()} />
              ) : grid.data.floors.length === 0 ? (
                <EmptyState>{t('property.emptyGrid')}</EmptyState>
              ) : (
                <>
                  <InventoryGrid floors={grid.data.floors} dimension={lens} onSelect={setSelected} selectedId={selected}
                    blockNames={Object.fromEntries((subdivisions.data ?? []).map((s) => [s.subdivisionCode, s.subdivisionName]))} />
                </>
              )}
            </div>
            {selected !== null && <PropertyPanel id={selected} onClose={() => setSelected(null)} />}
          </div>
          </>)}
        </>
      )}
    </>
  );
}
