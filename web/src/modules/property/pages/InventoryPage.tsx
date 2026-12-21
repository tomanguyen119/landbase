import { ExternalLink, LayoutGrid, Rows3, Table2 } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import {
  ButtonLink, Card, DataTable, Drawer, EdgeScroll, EmptyState, ErrorState, FilterBar, Loading, PageHeader, SegmentedControl, Select, Skeleton,
  type ActiveFilter, type DataColumn,
} from '../../../design-system';
import { InventoryGrid, type GridCellView, type GridDensity } from '../../../domain-ui/InventoryGrid';
import { DIMENSIONS, dimensionIcon, resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  pivotSummary, useActivePrice, useInventoryGrid, useInventorySummary, useProjectOptions, useProperty, usePropertyTypeName, useSubdivisionOptions,
  type SummaryPivot,
} from '../api';
import { InventoryLegend } from '../components/InventoryLegend';
import { ProjectSelect } from '../components/ProjectSelect';

const DENSITY_KEY = 'landcore.inventory.density';
const readDensity = (): GridDensity => {
  try {
    return localStorage.getItem(DENSITY_KEY) === 'compact' ? 'compact' : 'comfortable';
  } catch {
    return 'comfortable';
  }
};

/** Filter of the grid (client side, on the cells already loaded): code / unit search, product type, statuses of the lens. */
export function cellMatches(c: GridCellView, f: { search: string; type: string; statuses: ReadonlySet<string> }): boolean {
  const q = f.search.trim().toLowerCase();
  if (q && !c.propertyCode.toLowerCase().includes(q) && !(c.unitNo ?? '').toLowerCase().includes(q)) return false;
  if (f.type && c.propertyTypeCode !== f.type) return false;
  if (f.statuses.size > 0 && !f.statuses.has(c.status)) return false;
  return true;
}

type PivotRow = SummaryPivot['rows'][number];

function SummaryTable({ projectId, dimension }: { projectId: number; dimension: string }) {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const q = useInventorySummary(projectId, dimension);
  const { data: catalog } = useStatusCatalog();
  const p = useMemo(() => (q.data ? pivotSummary(q.data) : null), [q.data]);
  if (q.isPending) return <Skeleton lines={6} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  if (!p || p.rows.length === 0) return <EmptyState>{t('property.emptyGrid')}</EmptyState>;
  const totalRow: PivotRow = { key: '__total', subdivisionCode: t('property.summaryTotal'), propertyTypeCode: '', counts: p.totals, total: p.total };
  const isTotal = (r: PivotRow) => r.key === '__total';
  const columns: DataColumn<PivotRow>[] = [
    { key: 'sub', header: t('property.subdivision'), cell: (r) => <span className={isTotal(r) ? 'font-semibold' : 'num font-mono text-caption'}>{r.subdivisionCode}</span> },
    { key: 'type', header: t('property.type'), cell: (r) => (r.propertyTypeCode ? typeName(r.propertyTypeCode) : '') },
    ...p.statuses.map((s) => ({
      key: `s:${s}`, numeric: true, headerLabel: resolveStatusMeta(catalog, dimension, s).label,
      header: <StatusBadge dimension={dimension} code={s} compact />,
      cell: (r: PivotRow) => <span className={isTotal(r) ? 'font-semibold' : undefined}>{r.counts[s] ? formatNumber(r.counts[s]) : '—'}</span>,
    })),
    { key: 'total', header: t('property.summaryTotal'), numeric: true, cell: (r) => <span className="font-semibold">{formatNumber(r.total)}</span> },
  ];
  return (
    <Card padding="none">
      <DataTable caption={t('property.summaryCaption')} columns={columns} rows={[...p.rows, totalRow]} rowKey={(r) => r.key} density="compact" />
    </Card>
  );
}

function PropertyQuickView({ id }: { id: number }) {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const q = useProperty(id);
  const canSeePrice = useCan('prop.pricelist.view');
  const price = useActivePrice(id, canSeePrice);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} />;
  const p = q.data;
  return (
    <div className="flex flex-col gap-4 text-sm">
      <dl className="grid grid-cols-2 gap-3">
        <div><dt className="text-caption text-ink-muted">{t('property.type')}</dt><dd className="font-medium">{typeName(p.propertyTypeCode)}</dd></div>
        <div><dt className="text-caption text-ink-muted">{t('property.netArea')}</dt><dd className="num font-medium">{formatArea(p.netAreaM2)}</dd></div>
        <div><dt className="text-caption text-ink-muted">{t('property.bedrooms')}</dt><dd className="num font-medium">{p.bedrooms ?? '—'}</dd></div>
        <div><dt className="text-caption text-ink-muted">{t('property.direction')}</dt><dd className="font-medium">{p.direction ? t(`property.directions.${p.direction}`, { defaultValue: p.direction }) : '—'}</dd></div>
      </dl>
      {canSeePrice && price.data && (
        <div className="rounded-lg bg-surface-2 px-3 py-2.5">
          <div className="text-caption text-ink-subtle">{t('price.totalPrice')}</div>
          <div className="num font-display text-xl font-semibold tracking-tight text-ink">{formatVnd(price.data.totalPrice)}</div>
          <div className="num text-caption text-ink-muted">{t('price.unitPriceExVat')}: {formatVnd(price.data.unitPriceExVat)}</div>
        </div>
      )}
      {p.lockReason && (
        <div className="rounded-md border border-line bg-surface-2 p-2 text-caption">
          <span className="font-medium">{t('property.lockReason')}:</span> {p.lockReason}
        </div>
      )}
      <PropertyStatusStrip statuses={p.statuses} compact />
    </div>
  );
}

/**
 * Status mix of the units on screen (real counts from the grid), beside the grid on wide screens (ui-polish 2026-12): the total, then each status
 * of the lens with its count and share. Picking a unit opens the quick view; the panel stays as the overview.
 */
function MixPanel({ dimension, counts, total }: { dimension: string; counts: Record<string, number>; total: number }) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const statuses = (catalog?.dimensions.find((d) => d.code === dimension)?.statuses ?? []).filter((s) => (counts[s.code] ?? 0) > 0);
  if (total === 0) return null;
  return (
    <aside aria-label={t('property.mix')}
      className="hidden self-start rounded-lg border border-line bg-surface p-5 shadow-card lg:sticky lg:top-20 lg:block lg:min-w-72 lg:max-w-sm lg:flex-1">
      <h2 className="text-sm font-semibold text-ink">{t('property.mix')}</h2>
      <p className="num mt-1 font-display text-3xl font-semibold tracking-tight text-ink">
        {formatNumber(total)} <span className="text-sm font-medium text-ink-muted">{t('property.units')}</span>
      </p>
      <ul className="mt-4 flex flex-col gap-2 text-sm">
        {statuses.map((s) => (
          <li key={s.code} className="flex items-center gap-2.5">
            <span className="min-w-0 flex-1 truncate"><StatusBadge dimension={dimension} code={s.code} compact /></span>
            <span className="num font-semibold text-ink">{formatNumber(counts[s.code])}</span>
            <span className="num w-14 text-right text-caption text-ink-subtle">
              {(((counts[s.code] ?? 0) / total) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %
            </span>
          </li>
        ))}
      </ul>
      <p className="mt-5 border-t border-line pt-4 text-caption text-ink-subtle">{t('property.pickUnitHint')}</p>
    </aside>
  );
}

export function InventoryPage() {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const nav = useNavigate();
  const param = useParams().projectId;
  const projectId = param ? Number(param) : null;
  const [subdivisionId, setSubdivisionId] = useState<number | null>(null);
  const [lens, setLensState] = useState<string>('SALES');
  const [selected, setSelected] = useState<number | null>(null);
  const [view, setView] = useState<'grid' | 'summary'>('grid');
  const [density, setDensityState] = useState<GridDensity>(readDensity);
  const [search, setSearch] = useState('');
  const [type, setType] = useState('');
  const [statuses, setStatuses] = useState<ReadonlySet<string>>(new Set());
  const subdivisions = useSubdivisionOptions(projectId);
  const grid = useInventoryGrid(projectId, subdivisionId, lens);
  const { data: catalog } = useStatusCatalog();
  const total = grid.data ? Object.values(grid.data.counts).reduce((a, b) => a + b, 0) : 0;
  const dimName = (d: string) => catalog?.dimensions.find((x) => x.code === d)?.name ?? d;

  const setLens = (d: string) => { setLensState(d); setStatuses(new Set()); };
  const setDensity = (d: GridDensity) => {
    setDensityState(d);
    try { localStorage.setItem(DENSITY_KEY, d); } catch { /* storage unavailable: keep in memory */ }
  };
  const toggleStatus = (code: string) => setStatuses((s) => {
    const n = new Set(s);
    if (n.has(code)) n.delete(code); else n.add(code);
    return n;
  });
  const onSelect = useCallback((id: number) => setSelected(id), []);

  const filter = useMemo(() => ({ search, type, statuses }), [search, type, statuses]);
  const filtering = search.trim() !== '' || type !== '' || statuses.size > 0;
  const isMatch = useCallback((c: GridCellView) => cellMatches(c, filter), [filter]);
  const allCells = useMemo(() => grid.data?.floors.flatMap((f) => f.cells) ?? [], [grid.data]);
  const types = useMemo(() => [...new Set(allCells.map((c) => c.propertyTypeCode))].sort(), [allCells]);
  const matchCount = useMemo(() => (filtering ? allCells.filter(isMatch).length : null), [allCells, filtering, isMatch]);

  const active: ActiveFilter[] = [
    ...(search.trim() ? [{ key: 'q', label: t('property.searchChip', { q: search.trim() }), onRemove: () => setSearch('') }] : []),
    ...(type ? [{ key: 'type', label: t('property.typeChip', { code: type }), onRemove: () => setType('') }] : []),
    ...[...statuses].map((s) => ({ key: `s:${s}`, label: resolveStatusMeta(catalog, lens, s).label, onRemove: () => toggleStatus(s) })),
  ];

  const lensOptions = DIMENSIONS.map((d) => {
    const Icon = dimensionIcon[d];
    return { value: d, label: dimName(d), icon: <Icon /> };
  });

  return (
    <>
      <PageHeader
        title={t('property.inventory')}
        description={t('property.inventoryDescription')}
        toolbar={
          <>
            <ProjectSelect value={projectId === null ? '' : String(projectId)} onChange={(v) => {
              setSubdivisionId(null);
              setSelected(null);
              nav(v ? `/app/inventory/${v}` : '/app/inventory');
            }} />
            {projectId !== null && (
              <Select label={t('project.subdivisions')} hideLabel className="w-full min-w-0 max-w-full sm:w-64" value={subdivisionId === null ? '' : String(subdivisionId)}
                onChange={(e) => setSubdivisionId(e.target.value ? Number(e.target.value) : null)} placeholder={t('property.allSubdivisions')}
                options={(subdivisions.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
            )}
          </>
        }
      />

      {projectId === null ? (
        <ProjectOptionsState />
      ) : (
        <div className="flex flex-col gap-4">
          <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
            {/* phones: the lens strip scrolls sideways with a fading edge, so the cut reads as "more" rather than clipped */}
            <EdgeScroll wrapperClassName="-mx-1 min-w-0" className="px-1 pb-1">
              <SegmentedControl label={t('property.colorBy')} options={lensOptions} value={lens as (typeof DIMENSIONS)[number]} onChange={setLens} />
            </EdgeScroll>
            <div className="flex flex-wrap items-center gap-2">
              <SegmentedControl label={t('property.viewLabel')} value={view} onChange={setView}
                options={[{ value: 'grid', label: t('property.view.grid'), icon: <LayoutGrid /> }, { value: 'summary', label: t('property.view.summary'), icon: <Table2 /> }]} />
              {view === 'grid' && (
                <SegmentedControl label={t('property.density')} value={density} onChange={setDensity}
                  options={[{ value: 'comfortable', label: t('property.densities.comfortable'), icon: <LayoutGrid /> },
                    { value: 'compact', label: t('property.densities.compact'), icon: <Rows3 /> }]} />
              )}
            </div>
          </div>

          {view === 'summary' ? <SummaryTable projectId={projectId} dimension={lens} /> : (
            <>
              <FilterBar search={search} onSearch={setSearch} searchLabel={t('property.searchUnit')} active={active}
                onClearAll={() => { setSearch(''); setType(''); setStatuses(new Set()); }} resultCount={matchCount}>
                <Select label={t('property.filterType')} hideLabel className="w-full min-w-0 max-w-full sm:w-48" value={type} onChange={(e) => setType(e.target.value)}
                  placeholder={t('property.allTypes')} options={types.map((x) => ({ value: x, label: typeName(x) }))} />
              </FilterBar>
              {grid.data && <InventoryLegend dimension={lens} counts={grid.data.counts} active={statuses} onToggle={toggleStatus} />}
              {grid.isPending ? (
                <Skeleton className="h-64 w-full rounded-lg" />
              ) : grid.isError ? (
                <ErrorState error={grid.error} onRetry={() => void grid.refetch()} />
              ) : grid.data.floors.length === 0 ? (
                <EmptyState>{t('property.emptyGrid')}</EmptyState>
              ) : (
                <div className="flex flex-col gap-4 lg:flex-row">
                  <div className="flex min-w-0 flex-col gap-2 lg:max-w-max">
                    <InventoryGrid floors={grid.data.floors} dimension={lens} onSelect={onSelect} selectedId={selected} density={density}
                      isMatch={filtering ? isMatch : undefined} typeName={typeName}
                      blockNames={Object.fromEntries((subdivisions.data ?? []).map((s) => [s.subdivisionCode, s.subdivisionName]))} />
                    <div className="num text-caption text-ink-muted">{t('property.total', { count: total })}</div>
                  </div>
                  <MixPanel dimension={lens} counts={grid.data.counts} total={total} />
                </div>
              )}
            </>
          )}
        </div>
      )}
      {selected !== null && <QuickViewDrawer id={selected} onClose={() => setSelected(null)} />}
    </>
  );
}

function ProjectOptionsState() {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  if (projects.isError) return <ErrorState error={projects.error} onRetry={() => void projects.refetch()} />;
  return (
    <div className="rounded-lg border border-dashed border-line-strong bg-surface/60">
      <EmptyState icon={<LayoutGrid />} title={t('property.chooseProject')} description={t('property.chooseProjectHint')} />
    </div>
  );
}

/** Non-modal quick view beside the grid (the grid stays usable: choose another unit and the drawer follows). */
function QuickViewDrawer({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useProperty(id);
  return (
    <Drawer open modal={false} title={q.data?.propertyCode ?? t('property.detail')} description={t('property.detail')} onClose={onClose}
      footer={<ButtonLink variant="primary" to={`/app/properties/${id}`} icon={<ExternalLink />}>{t('property.openDetail')}</ButtonLink>}>
      <PropertyQuickView id={id} />
    </Drawer>
  );
}
