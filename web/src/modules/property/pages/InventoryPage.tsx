import {
  BadgePercent, ChartColumn, CircleCheck, CircleDashed, Columns3, Download, ExternalLink, Flag, GitCompareArrows, Hourglass, LayoutGrid, List, Lock, MapPin,
  Maximize2, Rows3, Tags, Wallet,
} from 'lucide-react';
import { useCallback, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import {
  Button, ButtonLink, Card, DataTable, Drawer, EmptyState, ErrorState, Input, Loading, OverflowMenu, SearchInput, SegmentedControl, Select, Skeleton,
  type DataColumn,
} from '../../../design-system';
import { InventoryGrid, OTHER_WING, formatPriceShort, wingOf, type FloorLayout, type GridCellView, type GridDensity } from '../../../domain-ui/InventoryGrid';
import { DIMENSIONS, dimensionIcon, resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber, formatVnd } from '../../../platform/format';
import { cx, focusRing } from '../../../design-system/utils';
import { palette } from '../../../design-system/tokens';
import { useTheme } from '../../../platform/theme';
import { useCan } from '../../../platform/permissions/useCan';
import {
  pivotSummary, useActivePrice, useInventoryGrid, useInventorySummary, useProjectOptions, useProperty, usePropertyTypeName, useSubdivisionOptions,
  type SummaryPivot,
} from '../api';
import { InventoryLegend } from '../components/InventoryLegend';
import { ProjectSelect } from '../components/ProjectSelect';
import { LcFloorPlan, LcProject, LcUnits } from '../../../design-system/icons';
import { ChartsView } from '../inventory/ChartsView';
import { FloorView } from '../inventory/FloorView';
import { ListView } from '../inventory/ListView';
import { downloadText, flattenUnits, floorOrder, roomsLabel, toCsv } from '../inventory/model';
import { TowerGraphic } from '../inventory/TowerGraphic';
import { UnitPanel } from '../inventory/UnitPanel';
import { CompareDialog } from '../inventory/CompareDialog';
import { GroupDonut } from '../inventory/GroupDonut';
import { GROUP_TOKEN, STATUS_GROUPS, codesOfGroup, groupCounts, type StatusGroup } from '../inventory/statusGroups';
import { ViewerControls, useFullscreen, useZoom } from '../inventory/ViewerControls';

const GROUP_ICON: Record<StatusGroup, ReactNode> = {
  OPEN: <Flag />, RESERVED: <Hourglass />, DEPOSITED: <Wallet />, SIGNED: <CircleCheck />, LOCKED: <Lock />, OTHER: <CircleDashed />,
};
/** Floors shown when the overview is collapsed: the top ones and the bottom ones (Master Prompt §6.3). */
const COLLAPSE_ABOVE = 16, KEEP_TOP = 6, KEEP_BOTTOM = 2;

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

export type WingStat = { code: string; name: string; note?: string | null; units: number; areaMin: number | null; areaMax: number | null; priceMin: number | null; priceMax: number | null };

/** Per-wing figures of the cells on screen (count, net area range, price range before VAT when prices are visible). */
export function wingStats(cells: GridCellView[], layouts: Record<string, FloorLayout>, wingCode: (c: GridCellView) => string): WingStat[] {
  const wings = new Map<string, WingStat>();
  for (const l of Object.values(layouts))
    for (const w of l.wings) if (!wings.has(w.code)) wings.set(w.code, { code: w.code, name: w.name, note: w.note, units: 0, areaMin: null, areaMax: null, priceMin: null, priceMax: null });
  if (wings.size === 0) return [];
  const span = (lo: number | null, hi: number | null, v: number | null | undefined) =>
    v === null || v === undefined ? [lo, hi] as const : [lo === null ? v : Math.min(lo, v), hi === null ? v : Math.max(hi, v)] as const;
  for (const c of cells) {
    const w = wings.get(wingCode(c));
    if (!w) continue;
    w.units++;
    [w.areaMin, w.areaMax] = span(w.areaMin, w.areaMax, c.netAreaM2);
    [w.priceMin, w.priceMax] = span(w.priceMin, w.priceMax, c.priceExVat);
  }
  return [...wings.values()];
}

const range = (lo: number | null, hi: number | null, f: (v: number) => string) =>
  lo === null || hi === null ? null : lo === hi ? f(lo) : `${f(lo)}–${f(hi)}`;

/**
 * Overview of the building beside the board on wide screens and with the summary table (ui 2026-12): the total, a proportional status bar,
 * each status of the lens with its count and share (a toggle that filters the board), and – when the building has wings – each wing's units,
 * net area range and price range before VAT.
 */
function OverviewPanel({ dimension, counts, total, active, onToggle, wings, className }: {
  dimension: string; counts: Record<string, number>; total: number; active?: ReadonlySet<string>; onToggle?: (code: string) => void;
  wings: WingStat[]; className?: string;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  const statuses = (catalog?.dimensions.find((d) => d.code === dimension)?.statuses ?? []).filter((s) => (counts[s.code] ?? 0) > 0);
  if (total === 0) return null;
  const pct = (n: number) => ((n / total) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 });
  return (
    <aside aria-label={t('property.overviewPanel')} className={cx('flex flex-col gap-4 rounded-xl border border-line bg-surface p-4 shadow-card', className)}>
      <div>
        <h2 className="text-caption font-semibold uppercase tracking-wide text-ink-subtle">{t('property.overviewPanel')}</h2>
        <p className="num mt-1 font-display text-3xl font-semibold tracking-tight text-ink">
          {formatNumber(total)} <span className="text-sm font-medium text-ink-muted">{t('property.units')}</span>
        </p>
        <div aria-hidden className="mt-3 flex h-2 overflow-hidden rounded-full bg-surface-2">
          {statuses.map((s) => (
            <span key={s.code} className="h-full" style={{ width: `${((counts[s.code] ?? 0) / total) * 100}%`,
              backgroundColor: palette[resolveStatusMeta(catalog, dimension, s.code).token][mode].border }} />
          ))}
        </div>
      </div>
      <div>
        <h3 className="mb-1.5 text-caption font-medium text-ink">{t('property.mix')}</h3>
        <ul className="flex flex-col gap-0.5 text-sm">
          {statuses.map((s) => {
            const on = active?.has(s.code) ?? false;
            const row = (
              <>
                <span className="min-w-0 flex-1 truncate text-left"><StatusBadge dimension={dimension} code={s.code} compact /></span>
                <span className="num font-semibold text-ink">{formatNumber(counts[s.code])}</span>
                <span className="num w-12 text-right text-caption text-ink-subtle">{pct(counts[s.code] ?? 0)} %</span>
              </>
            );
            return (
              <li key={s.code}>
                {onToggle ? (
                  <button type="button" aria-pressed={on} onClick={() => onToggle(s.code)}
                    aria-label={t('property.legendEntry', { label: resolveStatusMeta(catalog, dimension, s.code).label, count: counts[s.code] ?? 0 })}
                    className={cx('flex w-full items-center gap-2.5 rounded-md border px-1.5 py-1 transition-colors duration-fast', focusRing,
                      on ? 'border-primary bg-primary-soft' : 'border-transparent hover:bg-surface-2')}>{row}</button>
                ) : <div className="flex items-center gap-2.5 px-1.5 py-1">{row}</div>}
              </li>
            );
          })}
        </ul>
      </div>
      {wings.length > 0 && (
        <div>
          <h3 className="mb-1.5 text-caption font-medium text-ink">{t('property.wingStats')}</h3>
          <ul className="flex flex-col gap-2">
            {wings.map((w) => (
              <li key={w.code} className="rounded-lg border border-line bg-surface-2/50 px-2.5 py-2 text-caption">
                <div className="flex items-baseline gap-1.5">
                  <span className="rounded bg-primary/10 px-1 text-[11px] font-semibold text-primary">{w.code}</span>
                  <span className="font-semibold text-ink">{w.name}</span>
                  <span className="num ml-auto text-ink-muted">{t('property.wingUnits', { count: w.units })}</span>
                </div>
                {w.note && <div className="mt-0.5 truncate text-ink-subtle" title={w.note}>{w.note}</div>}
                <div className="num mt-1 flex flex-wrap gap-x-3 text-ink-muted">
                  {range(w.areaMin, w.areaMax, (v) => formatArea(v)) && <span>{range(w.areaMin, w.areaMax, (v) => formatArea(v))}</span>}
                  {range(w.priceMin, w.priceMax, formatPriceShort) && <span className="font-medium text-ink">{range(w.priceMin, w.priceMax, formatPriceShort)}</span>}
                </div>
              </li>
            ))}
          </ul>
        </div>
      )}
      <p className="border-t border-line pt-3 text-caption text-ink-subtle">{t('property.pickUnitHint')}</p>
    </aside>
  );
}

type BoardView = 'floor' | 'list' | 'overview' | 'charts';
const VIEWS: BoardView[] = ['floor', 'list', 'overview', 'charts'];

/** KPI tile of the board header: one display group of the SALES status (statusGroups.ts), with its colour and icon; a click filters the board. */
function KpiTile({ label, value, icon, color, active, onClick }: {
  label: string; value: number; icon?: ReactNode; color?: string; active?: boolean; onClick?: () => void;
}) {
  const body = (
    <>
      <span aria-hidden className="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg [&>svg]:h-5 [&>svg]:w-5"
        style={color ? { backgroundColor: `${color}1f`, color } : undefined}>{icon}</span>
      <span className="min-w-0 text-left">
        <span className="block truncate text-caption text-ink-muted">{label}</span>
        <span className="num block font-display text-xl font-semibold leading-tight tracking-tight" style={color ? { color } : undefined}>{formatNumber(value)}</span>
      </span>
    </>
  );
  const cls = 'flex min-w-[7.75rem] max-w-[15rem] flex-1 items-center gap-2.5 rounded-lg border px-2.5 py-2.5';
  return onClick ? (
    <button type="button" aria-pressed={active} onClick={onClick}
      className={cx(cls, focusRing, 'transition-colors duration-fast', active ? 'border-primary bg-primary-soft' : 'border-line bg-surface hover:bg-surface-2')}>{body}</button>
  ) : <div className={cx(cls, 'border-line bg-surface')}>{body}</div>;
}

export function InventoryPage() {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const nav = useNavigate();
  const [params, setParams] = useSearchParams();
  const param = useParams().projectId;
  const projectId = param ? Number(param) : null;
  const view: BoardView = VIEWS.includes(params.get('view') as BoardView) ? (params.get('view') as BoardView) : 'overview';
  const setView = (v: BoardView) => setParams((p) => { const n = new URLSearchParams(p); n.set('view', v); return n; }, { replace: true });
  const [subdivisionId, setSubdivisionId] = useState<number | null>(null);
  const [lens, setLensState] = useState<string>('SALES');
  const [selected, setSelected] = useState<number | null>(null);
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
  const [floorNo, setFloorNo] = useState<string | null>(null);
  const [checked, setChecked] = useState<number[]>([]);
  const [comparing, setComparing] = useState(false);
  const [expanded, setExpanded] = useState(false);
  const { zoom, zoomIn, zoomOut, fit } = useZoom();
  const overviewBox = useRef<HTMLDivElement>(null);
  const { fullscreen, toggle: toggleFullscreen } = useFullscreen(overviewBox);
  const subdivisions = useSubdivisionOptions(projectId);
  const projects = useProjectOptions();
  const grid = useInventoryGrid(projectId, subdivisionId, lens);
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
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
  const units = useMemo(() => flattenUnits(grid.data?.floors ?? [], layouts), [grid.data, layouts]);
  const allCells = units;
  const shown = useMemo(() => (filtering ? units.filter(isMatch) : units), [units, filtering, isMatch]);
  const floorsList = useMemo(() => floorOrder(units), [units]);
  const types = useMemo(() => [...new Set(allCells.map((c) => c.propertyTypeCode).filter((x): x is string => !!x))].sort(), [allCells]);
  const bedroomOptions = useMemo(() => [...new Set(allCells.map((c) => c.bedrooms).filter((x): x is number => x !== null && x !== undefined)
    .map((x) => Math.min(x, 4)))].sort((a, b) => a - b), [allCells]);
  const directions = useMemo(() => [...new Set(allCells.map((c) => c.direction).filter((x): x is string => !!x))].sort(), [allCells]);
  const views = useMemo(() => [...new Set(allCells.map((c) => (c.viewDescription ?? '').trim()).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'vi')), [allCells]);
  const wingOptions = useMemo(() => {
    const m = new Map<string, string>();
    for (const l of Object.values(layouts)) for (const w of l.wings) if (!m.has(w.code)) m.set(w.code, w.name);
    return [...m].map(([value, label]) => ({ value, label }));
  }, [layouts]);
  const wingFigures = useMemo(() => wingStats(allCells, layouts, wingCode), [allCells, layouts, wingCode]);
  const matchCount = filtering ? shown.length : null;
  const { ref: gridTop, height: gridHeight } = useFillHeight([view, grid.data !== undefined, projectId, wingOptions.length > 0, filtering]);

  // the building: the chosen subdivision, else the only one in the grid (its layout drives the floor plan)
  const subIds = useMemo(() => [...new Set(units.map((u) => u.subdivisionId).filter((x): x is number => x !== undefined))], [units]);
  const buildingId = subdivisionId ?? (subIds.length === 1 ? subIds[0]! : null);
  const building = (subdivisions.data ?? []).find((s) => s.id === buildingId);
  const buildingName = building ? `${building.subdivisionCode} · ${building.subdivisionName}` : undefined;
  const layout = buildingId !== null ? layouts[String(buildingId)] : undefined;
  const project = (projects.data ?? []).find((p) => p.id === projectId);
  const currentFloor = floorNo && floorsList.includes(floorNo) ? floorNo : (floorsList[0] ?? '');
  const catalogOrder = useMemo(() => [...(catalog?.dimensions.find((d) => d.code === lens)?.statuses ?? [])].sort((a, b) => a.sortOrder - b.sortOrder).map((s) => s.code), [catalog, lens]);
  // display groups over the SALES status, whatever the lens (KPI tiles, overview donut)
  const salesOrder = useMemo(() => [...(catalog?.dimensions.find((d) => d.code === 'SALES')?.statuses ?? [])].sort((a, b) => a.sortOrder - b.sortOrder).map((s) => s.code), [catalog]);
  const groups = useMemo(() => groupCounts(units.map((u) => u.statuses?.sales ?? (lens === 'SALES' ? u.status : null))), [units, lens]);
  const activeGroup = useMemo<StatusGroup | null>(() => {
    if (lens !== 'SALES' || statuses.size === 0) return null;
    return STATUS_GROUPS.find((g) => { const c = codesOfGroup(g, salesOrder); return c.length === statuses.size && c.every((x) => statuses.has(x)); }) ?? null;
  }, [lens, statuses, salesOrder]);
  const pickGroup = (g: StatusGroup) => {
    if (activeGroup === g) { setStatuses(new Set()); return; }
    setLensState('SALES');
    setStatuses(new Set(codesOfGroup(g, salesOrder)));
  };
  const selectedUnit = selected !== null ? units.find((u) => u.propertyId === selected) : undefined;
  const wingName = (code: string) => (code === OTHER_WING ? t('property.wingOther') : wingOptions.find((w) => w.value === code)?.label ?? code);
  const location = project ? [project.address, project.wardName, project.provinceName].filter(Boolean).join(', ') : '';
  const checkedUnits = useMemo(() => units.filter((u) => checked.includes(u.propertyId)), [units, checked]);
  const canCompare = checked.length >= 2 && checked.length <= 4;
  const openFloor = (f: string) => { setFloorNo(f); setView('floor'); };
  // collapsed overview: only when not filtering (never hide a match) and the building is tall
  const gridFloors = grid.data?.floors ?? [];
  const collapsible = !filtering && subdivisionId !== null || (!filtering && subIds.length === 1);
  const collapse = collapsible && !expanded && gridFloors.length > COLLAPSE_ABOVE;
  const hiddenFloors = collapse ? gridFloors.slice(KEEP_TOP, gridFloors.length - KEEP_BOTTOM) : [];
  const overviewFloors = collapse ? [...gridFloors.slice(0, KEEP_TOP), ...gridFloors.slice(gridFloors.length - KEEP_BOTTOM)] : gridFloors;
  const wingLabel = (c: string) => (c === OTHER_WING ? t('property.wingOther') : c);
  const buildingLabel = (id?: number) => (subdivisions.data ?? []).find((s) => s.id === id)?.subdivisionCode ?? '';
  const pricesVisible = grid.data?.pricesVisible !== false;

  const exportCsv = () => {
    const header = [t('property.code'), t('property.floor'), t('property.filterWing'), t('property.type'), t('property.listView.type'), t('property.netArea'),
      t('property.direction'), t('property.viewDescription'), ...(pricesVisible ? [t('price.priceExVat')] : []), dimName(lens)];
    const rows = shown.map((u) => [u.propertyCode, u.floorNo, wingLabel(u.wing), typeName(u.propertyTypeCode), roomsLabel(u), u.netAreaM2 ?? '',
      u.direction ? t(`property.directions.${u.direction}`, { defaultValue: u.direction }) : '', u.viewDescription ?? '',
      ...(pricesVisible ? [u.priceExVat ?? ''] : []), resolveStatusMeta(catalog, lens, u.status).label]);
    downloadText(`bang-hang-${project?.projectCode ?? projectId}${building ? `-${building.subdivisionCode}` : ''}.csv`, toCsv(header, rows));
  };

  const lensOptions = DIMENSIONS.map((d) => ({ value: d, label: dimName(d) }));
  const LensIcon = dimensionIcon[lens as (typeof DIMENSIONS)[number]];
  const narrow = 'w-full min-w-0';
  const viewLabel = t(`property.board.${view}`);

  const filters = (
    <section role="search" aria-label={t('property.filterGroup')} className="flex flex-wrap items-center gap-2 rounded-xl border border-line bg-surface px-3 py-2 shadow-card">
      <SearchInput value={search} onChange={setSearch} label={t('property.searchUnit')} className="w-full sm:w-40" />
      {types.length > 1 && (
        <Select label={t('property.filterType')} hideLabel className={cx(narrow, 'sm:w-36')} value={type} onChange={(e) => setType(e.target.value)}
          placeholder={t('property.allTypes')} options={types.map((x) => ({ value: x, label: typeName(x) }))} />
      )}
      {wingOptions.length > 0 && (
        <Select label={t('property.filterWing')} hideLabel className={cx(narrow, 'sm:w-36')} value={wing} onChange={(e) => setWing(e.target.value)}
          placeholder={t('property.allWings')} options={[...wingOptions, { value: OTHER_WING, label: t('property.wingOther') }]} />
      )}
      <Select label={t('property.filterBedrooms')} hideLabel className={cx(narrow, 'sm:w-36')} value={bedrooms} onChange={(e) => setBedrooms(e.target.value)}
        placeholder={t('property.allBedrooms')} disabled={bedroomOptions.length === 0}
        options={bedroomOptions.map((n) => ({ value: String(n), label: n >= 4 ? t('property.bedroomsPlus', { count: 4 }) : t('property.bedroomsN', { count: n }) }))} />
      <Select label={t('property.filterDirection')} hideLabel className={cx(narrow, 'sm:w-36')} value={direction} onChange={(e) => setDirection(e.target.value)}
        placeholder={t('property.allDirections')} disabled={directions.length === 0}
        options={directions.map((d) => ({ value: d, label: t('property.doorDirection', { dir: t(`property.directions.${d}`, { defaultValue: d }) }) }))} />
      <Select label={t('property.filterView')} hideLabel className={cx(narrow, 'sm:w-36')} value={viewDesc} onChange={(e) => setViewDesc(e.target.value)}
        placeholder={t('property.allViews')} disabled={views.length === 0} options={views.map((v) => ({ value: v, label: v }))} />
      <span className="flex items-center gap-1">
        <Input label={t('property.areaFrom')} hideLabel placeholder={t('property.areaFromShort')} inputMode="decimal" numeric className="w-20"
          value={areaMin} onChange={(e) => setAreaMin(e.target.value)} />
        <span aria-hidden className="text-ink-subtle">–</span>
        <Input label={t('property.areaTo')} hideLabel placeholder={t('property.areaToShort')} inputMode="decimal" numeric suffix="m²" className="w-24"
          value={areaMax} onChange={(e) => setAreaMax(e.target.value)} />
      </span>
      <div className={cx('flex items-center gap-1.5', narrow, 'sm:w-auto')}>
        {LensIcon && <LensIcon className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />}
        <Select label={t('property.colorBy')} hideLabel className="w-full sm:w-36" value={lens} onChange={(e) => setLens(e.target.value)} options={lensOptions} />
      </div>
      {filtering && (
        <span className="flex items-center gap-1.5">
          <span className="num rounded-full bg-primary-soft px-2 py-0.5 text-caption font-medium text-primary-dark" aria-live="polite">
            {t('ds.filter.results', { count: formatNumber(matchCount ?? 0) })}
          </span>
          <Button size="sm" variant="ghost" onClick={clearAll}>{t('ds.filter.clearAll')}</Button>
        </span>
      )}
    </section>
  );

  const panel = selected !== null && (
    <UnitPanel id={selected} dimension={lens} building={buildingName} project={project ? `${project.projectCode} – ${project.projectName}` : undefined}
      projectId={projectId ?? undefined} wing={selectedUnit && layout ? wingName(selectedUnit.wing) : undefined} onClose={() => setSelected(null)}
      className="sticky top-4 w-full shrink-0 self-start xl:w-80" />
  );

  return (
    <>
      <div className="mb-3 flex flex-wrap items-center gap-x-4 gap-y-2">
        <h1 className="font-display text-2xl font-semibold tracking-tight text-ink">
          {t('property.inventory')}{projectId !== null && <span className="text-ink-muted"> – {viewLabel}</span>}
        </h1>
        <span className="sr-only">{t('property.inventoryDescription')}</span>
        {projectId !== null && (
          <SegmentedControl label={t('property.board.label')} value={view} onChange={setView}
            options={[{ value: 'floor', label: t('property.board.floor'), icon: <LcFloorPlan /> }, { value: 'list', label: t('property.board.list'), icon: <List /> },
              { value: 'overview', label: t('property.board.overview'), icon: <LayoutGrid /> }, { value: 'charts', label: t('property.board.charts'), icon: <ChartColumn /> }]} />
        )}
        {projectId !== null && grid.data && (
          <div className="ml-auto flex items-center gap-2">
            <Button icon={<GitCompareArrows />} onClick={() => setComparing(true)} disabled={!canCompare}
              title={canCompare ? undefined : t('property.compare.hint')}>{t('property.compare.button')}{checked.length > 0 ? ` (${checked.length})` : ''}</Button>
            <Button icon={<Download />} onClick={exportCsv} disabled={shown.length === 0}>{t('property.board.export')}</Button>
            <OverflowMenu label={t('property.board.actions')} items={[
              { key: 'layout', label: t('property.board.configureWings'), icon: Columns3, onSelect: () => nav(`/app/projects/${projectId}?tab=structure`) },
              { key: 'prices', label: t('property.board.priceLists'), icon: Tags, onSelect: () => nav('/app/price-lists') },
              { key: 'policies', label: t('property.board.policies'), icon: BadgePercent, onSelect: () => nav(`/app/sales-policies?projectId=${projectId}`) },
              { key: 'units', label: t('property.board.unitList'), icon: List, onSelect: () => nav('/app/properties') },
            ]} />
          </div>
        )}
      </div>

      {projectId === null ? (
        <div className="flex flex-col gap-3">
          <ProjectSelect value="" onChange={(v) => v && nav(`/app/inventory/${v}`)} />
          <ProjectOptionsState />
        </div>
      ) : (
        <div className="flex flex-col gap-3">
          {/* project / building card with the status figures of the lens */}
          <section aria-label={t('property.board.summary')} className="flex flex-wrap items-stretch gap-3 rounded-xl border border-line bg-surface p-3 shadow-card">
            <div className="flex min-w-[16rem] flex-[1.4] items-center gap-3">
              <span aria-hidden className="flex h-14 w-14 shrink-0 items-center justify-center rounded-xl bg-gradient-to-br from-primary to-primary-dark text-on-primary [&>svg]:h-7 [&>svg]:w-7"><LcProject /></span>
              <div className="flex min-w-0 flex-1 flex-col gap-1.5">
                <ProjectSelect className="w-full" value={String(projectId)} onChange={(v) => {
                  setSubdivisionId(null); setSelected(null); setFloorNo(null); setChecked([]);
                  nav(v ? `/app/inventory/${v}?view=${view}` : '/app/inventory');
                }} />
                {location && <p className="flex items-center gap-1 truncate text-caption text-ink-muted"><MapPin className="h-3.5 w-3.5 shrink-0" aria-hidden />{location}</p>}
                <Select label={t('project.subdivisions')} hideLabel className="w-full" value={subdivisionId === null ? '' : String(subdivisionId)}
                  onChange={(e) => { setSubdivisionId(e.target.value ? Number(e.target.value) : null); setFloorNo(null); setSelected(null); setChecked([]); setExpanded(false); }}
                  placeholder={t('property.allSubdivisions')}
                  options={(subdivisions.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
              </div>
            </div>
            <div className="flex flex-[3] flex-wrap gap-2">
              <KpiTile label={t('property.board.totalUnits')} value={total} icon={<LcUnits />} color={undefined} />
              {STATUS_GROUPS.filter((g) => g !== 'OTHER' || groups.OTHER > 0).map((g) => (
                <KpiTile key={g} label={t(`property.groups.${g}`)} value={groups[g]} icon={GROUP_ICON[g]} color={palette[GROUP_TOKEN[g]][mode].fg}
                  active={activeGroup === g} onClick={() => pickGroup(g)} />
              ))}
            </div>
          </section>

          {filters}

          {grid.isPending ? (
            <Skeleton className="h-64 w-full rounded-lg" />
          ) : grid.isError ? (
            <ErrorState error={grid.error} onRetry={() => void grid.refetch()} />
          ) : units.length === 0 ? (
            <EmptyState>{t('property.emptyGrid')}</EmptyState>
          ) : view === 'floor' ? (
            <div className="flex flex-col gap-4 xl:flex-row xl:items-start">
              <FloorView units={units} floors={floorsList} floorNo={currentFloor} onFloor={(f) => setFloorNo(f)} layout={layout} dimension={lens}
                selectedId={selected} onSelect={onSelect} isMatch={filtering ? isMatch : undefined} buildingName={buildingName} catalogOrder={catalogOrder}
                typeName={typeName} configureHref={`/app/projects/${projectId}?tab=structure`} />
              {panel}
            </div>
          ) : view === 'list' ? (
            <div className="flex flex-col gap-4 xl:flex-row xl:items-start">
              <div className="min-w-0 flex-1">
                <ListView units={shown} dimension={lens} selectedId={selected} onSelect={onSelect} pricesVisible={pricesVisible} typeName={typeName}
                  wingLabel={wingLabel} fileName={`bang-hang-${project?.projectCode ?? projectId}`} checked={checked} onChecked={setChecked}
                  onCompare={(ids) => { setChecked(ids); setComparing(true); }} buildingLabel={buildingLabel} />
              </div>
              {panel}
            </div>
          ) : view === 'charts' ? (
            <div className="flex flex-col gap-4">
              <ChartsView units={shown} dimension={lens} wings={wingOptions.map((w) => ({ code: w.value, name: w.label }))} pricesVisible={pricesVisible}
                fileName={`bieu-do-${project?.projectCode ?? projectId}`} onPickFloor={openFloor} onPickGroup={(g) => { pickGroup(g); setView('list'); }} />
              <section aria-label={t('property.view.summary')} className="flex flex-col gap-2">
                <h2 className="text-sm font-semibold text-ink">{t('property.board.summaryTable')}</h2>
                <SummaryTable projectId={projectId} dimension={lens} />
              </section>
            </div>
          ) : (
            <div ref={gridTop} className="flex items-start gap-4">
              <div className="hidden w-56 shrink-0 flex-col gap-3 lg:flex">
                <div className="flex flex-col items-center gap-1 rounded-xl border border-line bg-gradient-to-b from-primary-soft/60 to-surface p-3 shadow-card">
                  <TowerGraphic floors={floorsList} />
                  <div className="w-full text-center">
                    {buildingName && <div className="truncate text-sm font-semibold text-ink">{buildingName}</div>}
                    <div className="num text-caption text-ink-muted">{t('property.buildingMeta', { floors: floorsList.length, units: total })}</div>
                  </div>
                </div>
                <GroupDonut counts={groups} title={t('property.board.buildingStats', { name: building?.subdivisionName ?? project?.projectName ?? '' })}
                  active={activeGroup} onPick={pickGroup} />
                <OverviewPanel dimension={lens} counts={grid.data.counts} total={total} active={statuses} onToggle={toggleStatus} wings={wingFigures} />
              </div>
              <div ref={overviewBox} className={cx('flex min-w-0 flex-col gap-2', density === 'overview' ? 'flex-1' : 'max-w-full', fullscreen && 'overflow-auto bg-canvas p-4')}>
                <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
                  {wingOptions.length > 0 && (
                    <SegmentedControl size="sm" label={t('property.filterWing')} value={wing || 'all'} onChange={(v) => setWing(v === 'all' ? '' : v)}
                      options={[{ value: 'all', label: t('property.board.allFloors') }, ...wingOptions.map((w) => ({ value: w.value, label: t('property.board.onlyWing', { name: w.label }) }))]} />
                  )}
                  <InventoryLegend dimension={lens} counts={grid.data.counts} active={statuses} onToggle={toggleStatus} compact />
                  <SegmentedControl size="sm" className="ml-auto" label={t('property.density')} value={density} onChange={setDensity}
                    options={[{ value: 'comfortable', label: t('property.densities.comfortable'), icon: <LayoutGrid /> },
                      { value: 'compact', label: t('property.densities.compact'), icon: <Rows3 /> },
                      { value: 'overview', label: t('property.densities.overview'), icon: <Maximize2 /> }]} />
                  {gridFloors.length > COLLAPSE_ABOVE && collapsible && (
                    <Button size="sm" variant="ghost" onClick={() => setExpanded((x) => !x)}>{expanded ? t('property.board.collapseFloors') : t('property.board.expandFloors')}</Button>
                  )}
                  <ViewerControls zoom={zoom} zoomIn={zoomIn} zoomOut={zoomOut} fit={fit} fullscreen={fullscreen} onFullscreen={toggleFullscreen} />
                </div>
                <div style={zoom !== 100 ? { zoom: zoom / 100 } : undefined}>
                  <InventoryGrid floors={overviewFloors} dimension={lens} onSelect={onSelect} selectedId={selected} density={density}
                    isMatch={filtering ? isMatch : undefined} typeName={typeName} layouts={layouts} maxHeight={fullscreen ? undefined : gridHeight}
                    blockNames={Object.fromEntries((subdivisions.data ?? []).map((s) => [s.subdivisionCode, s.subdivisionName]))}
                    onFloorClick={openFloor}
                    gapAfter={hiddenFloors.length > 0 ? {
                      floorNo: overviewFloors[KEEP_TOP - 1]!.floorNo,
                      label: t('property.board.moreFloors', { count: hiddenFloors.length, from: hiddenFloors[hiddenFloors.length - 1]!.floorNo, to: hiddenFloors[0]!.floorNo }),
                      onExpand: () => setExpanded(true),
                    } : undefined} />
                </div>
                <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 px-1 text-caption">
                  <span className="num text-ink-muted">{t('property.total', { count: total })}</span>
                  <span className="text-footnote text-ink-subtle">{pricesVisible ? t('property.priceNote') : t('property.pricesHidden')}</span>
                </div>
              </div>
            </div>
          )}
        </div>
      )}
      {view === 'overview' && selected !== null && <QuickViewDrawer id={selected} onClose={() => setSelected(null)} />}
      {comparing && checkedUnits.length >= 2 && (
        <CompareDialog units={checkedUnits.slice(0, 4)} onClose={() => setComparing(false)} pricesVisible={pricesVisible} typeName={typeName}
          wingLabel={wingLabel} buildingLabel={buildingLabel} />
      )}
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
