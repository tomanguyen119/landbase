import { ExternalLink, LayoutGrid, Maximize2, Rows3, Table2 } from 'lucide-react';
import { useCallback, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import {
  Button, ButtonLink, Card, DataTable, Drawer, EmptyState, ErrorState, Input, Loading, PageHeader, SearchInput, SegmentedControl, Select, Skeleton,
  type DataColumn,
} from '../../../design-system';
import { InventoryGrid, OTHER_WING, wingOf, type FloorLayout, type GridCellView, type GridDensity } from '../../../domain-ui/InventoryGrid';
import { DIMENSIONS, dimensionIcon, resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber, formatVnd } from '../../../platform/format';
import { cx } from '../../../design-system/utils';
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
    const v = localStorage.getItem(DENSITY_KEY);
    return v === 'compact' || v === 'overview' ? v : 'comfortable';
  } catch {
    return 'comfortable';
  }
};

export type CellFilter = {
  search: string; type: string; statuses: ReadonlySet<string>;
  /** V180 grid filters (optional): wing code (OTHER_WING = units in no wing), bedrooms, door direction, view, net area range in m². */
  wing?: string; bedrooms?: string; direction?: string; view?: string; areaMin?: number | null; areaMax?: number | null;
};

/**
 * Filter of the grid (client side, on the cells already loaded): code / unit search, product type, statuses of the lens, and – V180 – wing,
 * bedrooms ("4" = 4 or more), door direction, view and net area. `wingCode` gives the wing of a cell (from the building's layout).
 */
export function cellMatches(c: GridCellView, f: CellFilter, wingCode?: (c: GridCellView) => string): boolean {
  const q = f.search.trim().toLowerCase();
  if (q && !c.propertyCode.toLowerCase().includes(q) && !(c.unitNo ?? '').toLowerCase().includes(q)) return false;
  if (f.type && c.propertyTypeCode !== f.type) return false;
  if (f.statuses.size > 0 && !f.statuses.has(c.status)) return false;
  if (f.wing && (!wingCode || wingCode(c) !== f.wing)) return false;
  if (f.bedrooms) {
    const want = Number(f.bedrooms);
    if (c.bedrooms === null || c.bedrooms === undefined || (want >= 4 ? c.bedrooms < 4 : c.bedrooms !== want)) return false;
  }
  if (f.direction && c.direction !== f.direction) return false;
  if (f.view && (c.viewDescription ?? '').trim() !== f.view) return false;
  if ((f.areaMin ?? null) !== null || (f.areaMax ?? null) !== null) {
    if (c.netAreaM2 === null || c.netAreaM2 === undefined) return false;
    if (f.areaMin !== null && f.areaMin !== undefined && c.netAreaM2 < f.areaMin) return false;
    if (f.areaMax !== null && f.areaMax !== undefined && c.netAreaM2 > f.areaMax) return false;
  }
  return true;
}

const areaValue = (s: string) => {
  const v = Number(s.replace(',', '.'));
  return s.trim() === '' || !Number.isFinite(v) ? null : v;
};

/**
 * Height left for the grid below its top edge in the window (ui 2026-12: the whole board on one screen – the grid scrolls inside its frame,
 * floor numbers and wing names stay in view). Recomputed on resize and when the controls above change height.
 */
function useFillHeight(deps: unknown[]) {
  const ref = useRef<HTMLDivElement>(null);
  const [h, setH] = useState<string | undefined>(undefined);
  useLayoutEffect(() => {
    const measure = () => {
      const el = ref.current;
      if (!el || typeof window === 'undefined') return;
      const top = el.getBoundingClientRect().top + window.scrollY;
      setH(`${Math.max(360, Math.round(window.innerHeight - top - 40))}px`);
    };
    measure();
    window.addEventListener('resize', measure);
    return () => window.removeEventListener('resize', measure);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
  return { ref, height: h };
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
        <div><dt className="text-caption text-ink-muted">{t('property.bathrooms')}</dt><dd className="num font-medium">{p.bathrooms ?? '—'}</dd></div>
        <div><dt className="text-caption text-ink-muted">{t('property.direction')}</dt><dd className="font-medium">{p.direction ? t(`property.directions.${p.direction}`, { defaultValue: p.direction }) : '—'}</dd></div>
        <div><dt className="text-caption text-ink-muted">{t('property.viewDescription')}</dt><dd className="font-medium">{p.viewDescription ?? '—'}</dd></div>
      </dl>
      {canSeePrice && price.data && (
        <div className="rounded-lg bg-surface-2 px-3 py-2.5">
          <div className="text-caption text-ink-subtle">{t('price.totalPrice')}</div>
          <div className="num font-display text-xl font-semibold tracking-tight text-ink">{formatVnd(price.data.totalPrice)}</div>
          <div className="num text-caption text-ink-muted">{t('price.priceExVat')}: {formatVnd(price.data.priceExVat)}</div>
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
      className="self-start rounded-lg border border-line bg-surface p-5 shadow-card lg:min-w-72 lg:max-w-sm lg:flex-1">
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
  const [wing, setWing] = useState('');
  const [bedrooms, setBedrooms] = useState('');
  const [direction, setDirection] = useState('');
  const [viewDesc, setViewDesc] = useState('');
  const [areaMin, setAreaMin] = useState('');
  const [areaMax, setAreaMax] = useState('');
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
  const clearAll = () => {
    setSearch(''); setType(''); setStatuses(new Set()); setWing(''); setBedrooms(''); setDirection(''); setViewDesc(''); setAreaMin(''); setAreaMax('');
  };

  const layouts = useMemo<Record<string, FloorLayout>>(() => grid.data?.layouts ?? {}, [grid.data]);
  const wingCode = useCallback((c: GridCellView) => {
    const l = c.subdivisionId !== undefined ? layouts[String(c.subdivisionId)] : undefined;
    return l ? (wingOf(c.unitNo, l)?.code ?? OTHER_WING) : OTHER_WING;
  }, [layouts]);
  const filter = useMemo<CellFilter>(() => ({
    search, type, statuses, wing, bedrooms, direction, view: viewDesc, areaMin: areaValue(areaMin), areaMax: areaValue(areaMax),
  }), [search, type, statuses, wing, bedrooms, direction, viewDesc, areaMin, areaMax]);
  const filtering = search.trim() !== '' || type !== '' || statuses.size > 0 || wing !== '' || bedrooms !== '' || direction !== '' || viewDesc !== ''
    || filter.areaMin !== null || filter.areaMax !== null;
  const isMatch = useCallback((c: GridCellView) => cellMatches(c, filter, wingCode), [filter, wingCode]);
  const allCells = useMemo(() => grid.data?.floors.flatMap((f) => f.cells) ?? [], [grid.data]);
  const types = useMemo(() => [...new Set(allCells.map((c) => c.propertyTypeCode))].sort(), [allCells]);
  const bedroomOptions = useMemo(() => [...new Set(allCells.map((c) => c.bedrooms).filter((x): x is number => x !== null && x !== undefined)
    .map((x) => Math.min(x, 4)))].sort((a, b) => a - b), [allCells]);
  const directions = useMemo(() => [...new Set(allCells.map((c) => c.direction).filter((x): x is string => !!x))].sort(), [allCells]);
  const views = useMemo(() => [...new Set(allCells.map((c) => (c.viewDescription ?? '').trim()).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'vi')), [allCells]);
  const wingOptions = useMemo(() => {
    const m = new Map<string, string>();
    for (const l of Object.values(layouts)) for (const w of l.wings) if (!m.has(w.code)) m.set(w.code, w.note ? `${w.name} · ${w.note}` : w.name);
    return [...m].map(([value, label]) => ({ value, label }));
  }, [layouts]);
  const matchCount = useMemo(() => (filtering ? allCells.filter(isMatch).length : null), [allCells, filtering, isMatch]);
  const { ref: gridTop, height: gridHeight } = useFillHeight([view, grid.data !== undefined, projectId, wingOptions.length > 0, filtering]);

  const lensOptions = DIMENSIONS.map((d) => ({ value: d, label: dimName(d) }));
  const LensIcon = dimensionIcon[lens as (typeof DIMENSIONS)[number]];
  const narrow = 'w-full min-w-0';

  return (
    <>
      <PageHeader
        title={t('property.inventory')}
        className="!mb-3"
        actions={
          <>
            <ProjectSelect value={projectId === null ? '' : String(projectId)} onChange={(v) => {
              setSubdivisionId(null);
              setSelected(null);
              nav(v ? `/app/inventory/${v}` : '/app/inventory');
            }} />
            {projectId !== null && (
              <Select label={t('project.subdivisions')} hideLabel className="w-full min-w-0 max-w-full sm:w-56" value={subdivisionId === null ? '' : String(subdivisionId)}
                onChange={(e) => setSubdivisionId(e.target.value ? Number(e.target.value) : null)} placeholder={t('property.allSubdivisions')}
                options={(subdivisions.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
            )}
          </>
        }
      >
        <span className="sr-only">{t('property.inventoryDescription')}</span>
      </PageHeader>

      {projectId === null ? (
        <ProjectOptionsState />
      ) : (
        <div className="flex flex-col gap-2">
          {/* one row of controls (wraps on narrow screens): lens, search and the unit filters, then the view switches */}
          <div role="search" className="flex flex-wrap items-center gap-2">
            <div className={cx('flex items-center gap-1.5', narrow, 'sm:w-auto')}>
              {LensIcon && <LensIcon className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />}
              <Select label={t('property.colorBy')} hideLabel className="w-full sm:w-40" value={lens} onChange={(e) => setLens(e.target.value)} options={lensOptions} />
            </div>
            {view === 'grid' && (
              <>
                <SearchInput value={search} onChange={setSearch} label={t('property.searchUnit')} className="w-full sm:w-40" />
                {types.length > 1 && (
                  <Select label={t('property.filterType')} hideLabel className={cx(narrow, 'sm:w-36')} value={type} onChange={(e) => setType(e.target.value)}
                    placeholder={t('property.allTypes')} options={types.map((x) => ({ value: x, label: typeName(x) }))} />
                )}
                {wingOptions.length > 0 && (
                  <Select label={t('property.filterWing')} hideLabel className={cx(narrow, 'sm:w-44')} value={wing} onChange={(e) => setWing(e.target.value)}
                    placeholder={t('property.allWings')} options={[...wingOptions, { value: OTHER_WING, label: t('property.wingOther') }]} />
                )}
                <Select label={t('property.filterBedrooms')} hideLabel className={cx(narrow, 'sm:w-36')} value={bedrooms} onChange={(e) => setBedrooms(e.target.value)}
                  placeholder={t('property.allBedrooms')} disabled={bedroomOptions.length === 0}
                  options={bedroomOptions.map((n) => ({ value: String(n), label: n >= 4 ? t('property.bedroomsPlus', { count: 4 }) : t('property.bedroomsN', { count: n }) }))} />
                <Select label={t('property.filterDirection')} hideLabel className={cx(narrow, 'sm:w-36')} value={direction} onChange={(e) => setDirection(e.target.value)}
                  placeholder={t('property.allDirections')} disabled={directions.length === 0}
                  options={directions.map((d) => ({ value: d, label: t('property.doorDirection', { dir: t(`property.directions.${d}`, { defaultValue: d }) }) }))} />
                <Select label={t('property.filterView')} hideLabel className={cx(narrow, 'sm:w-40')} value={viewDesc} onChange={(e) => setViewDesc(e.target.value)}
                  placeholder={t('property.allViews')} disabled={views.length === 0} options={views.map((v) => ({ value: v, label: v }))} />
                <span className="flex items-center gap-1">
                  <Input label={t('property.areaFrom')} hideLabel placeholder={t('property.areaFromShort')} inputMode="decimal" numeric className="w-24"
                    value={areaMin} onChange={(e) => setAreaMin(e.target.value)} />
                  <span aria-hidden className="text-ink-subtle">–</span>
                  <Input label={t('property.areaTo')} hideLabel placeholder={t('property.areaToShort')} inputMode="decimal" numeric suffix="m²" className="w-28"
                    value={areaMax} onChange={(e) => setAreaMax(e.target.value)} />
                </span>
                {filtering && (
                  <span className="flex items-center gap-2">
                    <span className="num text-caption text-ink-muted" aria-live="polite">{t('ds.filter.results', { count: formatNumber(matchCount ?? 0) })}</span>
                    <Button size="sm" variant="ghost" onClick={clearAll}>{t('ds.filter.clearAll')}</Button>
                  </span>
                )}
              </>
            )}
            <div className="ml-auto flex flex-wrap items-center gap-2">
              <SegmentedControl size="sm" label={t('property.viewLabel')} value={view} onChange={setView}
                options={[{ value: 'grid', label: t('property.view.grid'), icon: <LayoutGrid /> }, { value: 'summary', label: t('property.view.summary'), icon: <Table2 /> }]} />
              {view === 'grid' && (
                <SegmentedControl size="sm" label={t('property.density')} value={density} onChange={setDensity}
                  options={[{ value: 'comfortable', label: t('property.densities.comfortable'), icon: <LayoutGrid /> },
                    { value: 'compact', label: t('property.densities.compact'), icon: <Rows3 /> },
                    { value: 'overview', label: t('property.densities.overview'), icon: <Maximize2 /> }]} />
              )}
            </div>
          </div>

          {view === 'summary' ? (
            // the status mix sits with the summary, so the grid view keeps the whole width for the floors (ui 2026-12)
            <div className="flex flex-col gap-4 lg:flex-row lg:items-start">
              <div className="min-w-0 flex-1"><SummaryTable projectId={projectId} dimension={lens} /></div>
              {grid.data && <MixPanel dimension={lens} counts={grid.data.counts} total={total} />}
            </div>
          ) : (
            <>
              {grid.data && <InventoryLegend dimension={lens} counts={grid.data.counts} active={statuses} onToggle={toggleStatus} compact
                trailing={grid.data.pricesVisible === false ? t('property.pricesHidden') : t('property.priceNote')} />}
              {grid.isPending ? (
                <Skeleton className="h-64 w-full rounded-lg" />
              ) : grid.isError ? (
                <ErrorState error={grid.error} onRetry={() => void grid.refetch()} />
              ) : grid.data.floors.length === 0 ? (
                <EmptyState>{t('property.emptyGrid')}</EmptyState>
              ) : (
                <div ref={gridTop} className="flex flex-col gap-4">
                  <div className={cx('flex min-w-0 flex-col gap-1', density === 'overview' && 'w-full')}>
                    <InventoryGrid floors={grid.data.floors} dimension={lens} onSelect={onSelect} selectedId={selected} density={density}
                      isMatch={filtering ? isMatch : undefined} typeName={typeName} layouts={layouts} maxHeight={gridHeight}
                      blockNames={Object.fromEntries((subdivisions.data ?? []).map((s) => [s.subdivisionCode, s.subdivisionName]))} />
                    <div className="num text-caption text-ink-muted">{t('property.total', { count: total })}</div>
                  </div>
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
