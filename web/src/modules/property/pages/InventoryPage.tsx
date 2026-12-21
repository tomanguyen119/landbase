import { Building2, ExternalLink, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { EdgeScroll, EmptyState, ErrorState, Loading, PageHeader, cx } from '../../../design-system';
import { InventoryGrid } from '../../../domain-ui/InventoryGrid';
import { DIMENSIONS, dimensionIcon, resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { palette } from '../../../design-system/tokens';
import { useTheme } from '../../../platform/theme';
import { useCan } from '../../../platform/permissions/useCan';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber, formatVnd } from '../../../platform/format';
import { pivotSummary, useActivePrice, useInventoryGrid, useInventorySummary, useProjectOptions, useProperty, useSubdivisionOptions, usePropertyTypeName } from '../api';

function SummaryTable({ projectId, dimension }: { projectId: number; dimension: string }) {
  const typeName = usePropertyTypeName();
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
              <td className="py-1 pr-2">{r.subdivisionCode}</td><td className="py-1 pr-2">{typeName(r.propertyTypeCode)}</td>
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

const panelCls = 'lb-card self-start border border-line bg-surface p-5 lg:sticky lg:top-20 lg:min-w-80 lg:max-w-md lg:flex-1 lg:rounded-xl';

/** Status mix of the units on screen (real counts from the grid), shown beside the grid until a unit is picked. */
function MixPanel({ dimension, counts, total }: { dimension: string; counts: Record<string, number>; total: number }) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((x) => x.mode);
  const statuses = (catalog?.dimensions.find((d) => d.code === dimension)?.statuses ?? []).filter((s) => (counts[s.code] ?? 0) > 0);
  if (total === 0) return null;
  return (
    <aside aria-label={t('property.mix')} className={cx(panelCls, 'hidden lg:block')}>
      <h2 className="text-sm font-semibold text-ink">{t('property.mix')}</h2>
      <p className="mt-1 font-display text-3xl font-semibold tracking-tight tabular-nums text-ink">
        {formatNumber(total)} <span className="text-sm font-medium text-ink-muted">{t('property.units')}</span>
      </p>
      <div className="mt-4 flex h-2.5 overflow-hidden rounded-full bg-surface-2" aria-hidden>
        {statuses.map((s) => (
          <span key={s.code} className="h-full border-r-2 border-surface last:border-r-0"
            style={{ width: `${((counts[s.code] ?? 0) / total) * 100}%`, background: palette[resolveStatusMeta(catalog, dimension, s.code).token][mode].border }} />
        ))}
      </div>
      <ul className="mt-4 flex flex-col gap-2 text-sm">
        {statuses.map((s) => {
          const meta = resolveStatusMeta(catalog, dimension, s.code);
          return (
            <li key={s.code} className="flex items-center gap-2.5">
              <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-full" style={{ background: palette[meta.token][mode].border }} />
              <span className="min-w-0 flex-1 truncate text-ink-muted">{meta.label}</span>
              <span className="font-semibold tabular-nums text-ink">{formatNumber(counts[s.code])}</span>
              <span className="w-12 text-right text-xs tabular-nums text-ink-subtle">{(((counts[s.code] ?? 0) / total) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %</span>
            </li>
          );
        })}
      </ul>
      <p className="mt-5 border-t border-line pt-4 text-xs text-ink-subtle">{t('property.pickUnitHint')}</p>
    </aside>
  );
}

function PropertyPanel({ id, onClose }: { id: number; onClose: () => void }) {
  const typeName = usePropertyTypeName();
  const { t } = useTranslation();
  const q = useProperty(id);
  const canSeePrice = useCan('prop.pricelist.view');
  const price = useActivePrice(id, canSeePrice);
  return (
    <>
    {/* phones: a bottom sheet over the grid (the grid is long; a panel below it would be off-screen) */}
    <div aria-hidden className="fixed inset-0 z-30 bg-navy/30 lg:hidden" onClick={onClose} />
    <aside aria-label={t('property.detail')}
      className={cx(panelCls, 'fixed inset-x-0 bottom-0 z-40 max-h-[70vh] overflow-y-auto rounded-t-2xl pb-safe shadow-2xl lg:static lg:max-h-none lg:overflow-visible lg:shadow-none')}>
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
            {typeName(q.data.propertyTypeCode)} · {formatArea(q.data.netAreaM2)}
            {q.data.bedrooms !== null && ` · ${q.data.bedrooms} PN`}
            {q.data.direction && ` · ${t(`property.directions.${q.data.direction}`, { defaultValue: q.data.direction })}`}
          </div>
          {q.data.lockReason && (
            <div className="rounded-md bg-surface-2 p-2 text-xs">
              {t('property.lockReason')}: {q.data.lockReason}
            </div>
          )}
          {canSeePrice && price.data && (
            <div className="rounded-lg bg-surface-2 px-3 py-2.5">
              <div className="text-xs text-ink-subtle">{t('price.totalPrice')}</div>
              <div className="font-display text-xl font-semibold tracking-tight tabular-nums text-ink">{formatVnd(price.data.totalPrice)}</div>
              <div className="text-xs text-ink-muted tabular-nums">{t('price.unitPriceExVat')}: {formatVnd(price.data.unitPriceExVat)}</div>
            </div>
          )}
          <PropertyStatusStrip statuses={q.data.statuses} compact />
          <Link to={`/app/properties/${id}`} className="inline-flex items-center gap-1 text-link hover:underline">
            {t('property.openDetail')}
            <ExternalLink className="h-3.5 w-3.5" aria-hidden />
          </Link>
        </div>
      )}
    </aside>
    </>
  );
}

export function InventoryPage() {
  const typeName = usePropertyTypeName();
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
        <label className="flex w-full items-center gap-2 text-sm sm:w-auto">
          <span className="sr-only">{t('property.chooseProject')}</span>
          <select
            className={cx(select, 'w-full min-w-0 sm:w-auto')}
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
          <select className={cx(select, 'w-full min-w-0 sm:w-auto')} aria-label={t('project.subdivisions')} value={subdivisionId ?? ''} onChange={(e) => setSubdivisionId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">{t('property.allSubdivisions')}</option>
            {subdivisions.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {s.subdivisionCode} · {s.subdivisionName}
              </option>
            ))}
          </select>
        )}
        {projectId !== null && (
          <span className="flex w-full shrink-0 rounded-lg border border-line bg-surface-2 p-0.5 sm:ml-auto sm:inline-flex sm:w-auto">
            {(['grid', 'summary'] as const).map((v) => (
              <button key={v} aria-pressed={view === v} onClick={() => setView(v)}
                className={cx('flex-1 whitespace-nowrap rounded-md px-3 py-1 text-sm transition-colors duration-150 sm:flex-none [@media(pointer:coarse)]:py-2.5', view === v ? 'bg-surface font-medium text-ink shadow-sm' : 'text-ink-muted hover:text-ink')}>
                {t(`property.view.${v}`)}
              </button>
            ))}
          </span>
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
          <EdgeScroll role="tablist" aria-label={t('property.colorBy')} wrapperClassName="-mx-4 mb-4 sm:mx-0"
            className="flex items-center gap-1 px-4 pb-1 sm:px-0 [@media(pointer:coarse)]:-my-2 [@media(pointer:coarse)]:py-2">
            <span className="mr-1 shrink-0 whitespace-nowrap text-xs font-medium text-ink-subtle">{t('property.colorBy')}</span>
            {DIMENSIONS.map((d) => {
              const Icon = dimensionIcon[d];
              return (
                <button
                  key={d}
                  role="tab"
                  aria-selected={lens === d}
                  onClick={() => setLens(d)}
                  className={cx("relative inline-flex shrink-0 items-center gap-1.5 whitespace-nowrap rounded-full px-3 py-1 text-sm transition-colors duration-150 [@media(pointer:coarse)]:after:absolute [@media(pointer:coarse)]:after:-inset-y-2 [@media(pointer:coarse)]:after:inset-x-0 [@media(pointer:coarse)]:after:content-['']", lens === d ? 'bg-primary font-medium text-white dark:text-navy' : 'text-ink-muted hover:bg-surface-2 hover:text-ink')}
                >
                  <Icon className="h-3.5 w-3.5" aria-hidden />
                  {catalog?.dimensions.find((x) => x.code === d)?.name ?? d}
                </button>
              );
            })}
          </EdgeScroll>

          {view === 'summary' ? <SummaryTable projectId={projectId} dimension={lens} /> : (<>
          {grid.data && (
            // phones: unit total on its own line, then the legend as one edge-to-edge swipeable row; wider screens: legend then total on the right
            <div className="mb-3 flex flex-col gap-1.5 sm:flex-row sm:items-start sm:gap-3">
              <EdgeScroll aria-label={t('property.legend')} wrapperClassName="-mx-4 flex-1 sm:mx-0"
                className="flex items-center gap-2 px-4 pb-1 sm:flex-wrap sm:overflow-visible sm:px-0 sm:pb-0">
                {dimStatuses
                  .filter((s) => (grid.data.counts[s.code] ?? 0) > 0)
                  .map((s) => (
                    <span key={s.code} className="inline-flex shrink-0 items-center gap-1.5 whitespace-nowrap rounded-full border border-line bg-surface py-0.5 pl-0.5 pr-2.5 text-xs">
                      <StatusBadge dimension={lens} code={s.code} />
                      <span className="font-semibold tabular-nums text-ink">{formatNumber(grid.data.counts[s.code])}</span>
                    </span>
                  ))}
              </EdgeScroll>
              <span className="order-first shrink-0 whitespace-nowrap text-xs text-ink-muted sm:order-none sm:pt-0.5 sm:text-sm">{t('property.total', { count: total })}</span>
            </div>
          )}

          <div className="flex flex-col gap-4 lg:flex-row">
            <div className="min-w-0 lg:max-w-max">
              {grid.isPending ? (
                <Loading />
              ) : grid.isError ? (
                <ErrorState error={grid.error} onRetry={() => void grid.refetch()} />
              ) : grid.data.floors.length === 0 ? (
                <EmptyState>{t('property.emptyGrid')}</EmptyState>
              ) : (
                <>
                  <InventoryGrid floors={grid.data.floors} dimension={lens} onSelect={setSelected} selectedId={selected} typeName={typeName}
                    blockNames={Object.fromEntries((subdivisions.data ?? []).map((s) => [s.subdivisionCode, s.subdivisionName]))} />
                </>
              )}
            </div>
            {selected !== null ? <PropertyPanel id={selected} onClose={() => setSelected(null)} />
              : grid.data && grid.data.floors.length > 0 && <MixPanel dimension={lens} counts={grid.data.counts} total={total} />}
          </div>
          </>)}
        </>
      )}
    </>
  );
}
