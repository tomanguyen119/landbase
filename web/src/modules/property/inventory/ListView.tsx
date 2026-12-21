import { ArrowDown, ArrowUp, ArrowUpDown, Check, ChevronLeft, ChevronRight, Columns3, FileSpreadsheet, GitCompareArrows, MoreHorizontal, X } from 'lucide-react';
import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Popover, cx, focusRing, pageList } from '../../../design-system';
import { compareUnit, formatPriceShort } from '../../../domain-ui/InventoryGrid';
import { resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatNumber } from '../../../platform/format';
import { downloadText, roomsLabel, toCsv, type InvUnit } from './model';

/**
 * "Danh sách" view of the inventory board (Bảng hàng redesign 2026-12): one row per unit of the filtered set, sortable, paged, with a
 * checkbox selection (controlled by the page, shared with the other views) for export and comparison that is independent of the unit opened
 * in the detail panel (row click / Enter / "…" → onSelect). Prices appear only when the user may see them – in the table and in the CSV alike.
 * No bulk status change here on purpose: status moves only through the transaction workflow.
 */
export type SortKey = 'code' | 'building' | 'floor' | 'area' | 'price' | 'status';
export type Sort = { key: SortKey; dir: 'asc' | 'desc' };
const DEFAULT_SORT: Sort = { key: 'floor', dir: 'desc' };
export const PAGE_SIZES = [10, 20, 50, 100];
export const COLUMNS_STORAGE_KEY = 'lc.inventory.list.columns';
const COMPARE_MIN = 2;
const COMPARE_MAX = 4;

/** Optional columns, in display order (checkbox and "Mã căn" are always shown). */
export type ColKey = 'building' | 'floor' | 'wing' | 'type' | 'grossArea' | 'netArea' | 'direction' | 'view' | 'price' | 'status' | 'actions';
const COLS: ColKey[] = ['building', 'floor', 'wing', 'type', 'grossArea', 'netArea', 'direction', 'view', 'price', 'status', 'actions'];
const AREA_COLS: ColKey[] = ['grossArea', 'netArea'];

const collator = new Intl.Collator('vi', { numeric: true, sensitivity: 'base' });
const isNil = (v: unknown): v is null | undefined => v === null || v === undefined;

/** Area "tim tường": the grid does not send it yet (backend gap) – read when present, never invented. */
export const grossAreaOf = (u: InvUnit): number | null => (u as InvUnit & { grossAreaM2?: number | null }).grossAreaM2 ?? null;

/** Default order (floor high → low, unit low → high) – also the tie-breaker of every other sort. */
function byFloorThenUnit(a: InvUnit, b: InvUnit) {
  return -compareUnit(a.floorNo, b.floorNo) || compareUnit(a.unitNo ?? '', b.unitNo ?? '') || collator.compare(a.propertyCode, b.propertyCode);
}

export function sortUnits(units: InvUnit[], sort: Sort, ctx: { building?: (u: InvUnit) => string; statusRank?: (code: string) => number } = {}): InvUnit[] {
  const sign = sort.dir === 'asc' ? 1 : -1;
  const num = (get: (u: InvUnit) => number | null | undefined) => (a: InvUnit, b: InvUnit) => {
    const x = get(a), y = get(b);
    if (isNil(x) && isNil(y)) return 0;
    if (isNil(x)) return 1; // empty values last in both directions
    if (isNil(y)) return -1;
    return sign * (x - y);
  };
  const text = (get: (u: InvUnit) => string) => (a: InvUnit, b: InvUnit) => {
    const x = get(a), y = get(b);
    if (!x && !y) return 0;
    if (!x) return 1;
    if (!y) return -1;
    return sign * collator.compare(x, y);
  };
  const primary: (a: InvUnit, b: InvUnit) => number =
    sort.key === 'code' ? (a, b) => sign * collator.compare(a.propertyCode, b.propertyCode)
      : sort.key === 'floor' ? (a, b) => sign * compareUnit(a.floorNo, b.floorNo)
        : sort.key === 'building' ? text((u) => ctx.building?.(u) ?? '')
          : sort.key === 'status' ? (ctx.statusRank ? num((u) => ctx.statusRank!(u.status)) : text((u) => u.status))
            : sort.key === 'area' ? num((u) => u.netAreaM2) : num((u) => u.priceExVat);
  return [...units].sort((a, b) => primary(a, b) || byFloorThenUnit(a, b));
}

function readHidden(): Set<ColKey> {
  try {
    const raw = localStorage.getItem(COLUMNS_STORAGE_KEY);
    const arr: unknown = raw ? JSON.parse(raw) : [];
    return new Set(Array.isArray(arr) ? arr.filter((x): x is ColKey => COLS.includes(x as ColKey)) : []);
  } catch { return new Set(); }
}

export type ListViewProps = {
  units: InvUnit[];
  dimension: string;
  selectedId: number | null;
  onSelect: (id: number) => void;
  pricesVisible: boolean;
  typeName: (code: string) => string;
  wingLabel: (code: string) => string;
  /** Building ("Tòa") of a unit by its subdivision id; the column is shown only when given. */
  buildingLabel?: (subdivisionId?: number) => string;
  fileName: string;
  /** Checked units (controlled, ids). */
  checked: number[];
  onChecked: (ids: number[]) => void;
  /** Compare 2–4 checked units (button shown only when given). */
  onCompare?: (ids: number[]) => void;
};

export function ListView({ units, dimension, selectedId, onSelect, pricesVisible, typeName, wingLabel, buildingLabel, fileName, checked, onChecked, onCompare }: ListViewProps) {
  const { t } = useTranslation();
  const catalog = useStatusCatalog().data;
  const [sort, setSort] = useState<Sort>(DEFAULT_SORT);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(PAGE_SIZES[0]!);
  const [hidden, setHidden] = useState<Set<ColKey>>(readHidden);

  const checkedSet = useMemo(() => new Set(checked), [checked]);
  const building = buildingLabel ? (u: InvUnit) => buildingLabel(u.subdivisionId) : undefined;
  const statusRank = useMemo(() => {
    const dim = catalog?.dimensions.find((d) => d.code === dimension);
    if (!dim) return undefined;
    const order = new Map(dim.statuses.map((s) => [s.code, s.sortOrder]));
    return (code: string) => order.get(code) ?? Number.MAX_SAFE_INTEGER;
  }, [catalog, dimension]);

  // Columns that can exist for this user / data, then those the user keeps visible.
  const available = COLS.filter((c) => (c !== 'price' || pricesVisible) && (c !== 'building' || !!buildingLabel));
  const visible = available.filter((c) => !hidden.has(c));
  const areaVisible = visible.filter((c) => AREA_COLS.includes(c));
  const grouped = areaVisible.length > 0;

  const effectiveSort =
    (!pricesVisible && sort.key === 'price') || (!buildingLabel && sort.key === 'building') ? DEFAULT_SORT : sort;
  const sorted = useMemo(() => sortUnits(units, effectiveSort, { building, statusRank }),
    [units, effectiveSort.key, effectiveSort.dir, buildingLabel, statusRank]);
  const total = sorted.length;
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const current = Math.min(page, pages);
  const rows = sorted.slice((current - 1) * pageSize, current * pageSize);

  // A new filter result starts on page 1.
  const prevCount = useRef(total);
  useEffect(() => {
    if (prevCount.current !== total) { prevCount.current = total; setPage(1); }
  }, [total]);

  // A unit picked elsewhere (grid, search) is brought into view.
  useEffect(() => {
    if (selectedId === null) return;
    const i = sorted.findIndex((u) => u.propertyId === selectedId);
    if (i >= 0) setPage(Math.floor(i / pageSize) + 1);
  }, [selectedId]);

  // Only units still in the filtered set count as selected.
  const chosen = useMemo(() => sorted.filter((u) => checkedSet.has(u.propertyId)), [sorted, checkedSet]);
  const pageChecked = rows.filter((u) => checkedSet.has(u.propertyId)).length;
  const allOnPage = rows.length > 0 && pageChecked === rows.length;

  const toggle = (id: number) => onChecked(checkedSet.has(id) ? checked.filter((x) => x !== id) : [...checked, id]);
  const togglePage = () => {
    const onPage = new Set(rows.map((u) => u.propertyId));
    onChecked(allOnPage ? checked.filter((x) => !onPage.has(x)) : [...checked, ...rows.map((u) => u.propertyId).filter((x) => !checkedSet.has(x))]);
  };

  const setColumn = (c: ColKey, show: boolean) => setHidden((h) => {
    const n = new Set(h);
    if (show) n.delete(c); else n.add(c);
    try { localStorage.setItem(COLUMNS_STORAGE_KEY, JSON.stringify([...n])); } catch { /* storage unavailable: keep in memory */ }
    return n;
  });
  const resetColumns = () => {
    setHidden(new Set());
    try { localStorage.removeItem(COLUMNS_STORAGE_KEY); } catch { /* ignore */ }
  };

  const sortBy = (key: SortKey) => {
    setSort((s) => (s.key === key ? { key, dir: s.dir === 'asc' ? 'desc' : 'asc' } : { key, dir: key === 'floor' ? 'desc' : 'asc' }));
    setPage(1);
  };

  const dirLabel = (d: string | null | undefined) => (d ? t(`property.directions.${d}`, { defaultValue: d }) : '');

  const exportCsv = (list: InvUnit[]) => {
    const header = [t('property.code'), ...(building ? [t('property.listView.building')] : []), t('property.floor'), t('property.listView.wing'),
      t('property.listView.productType'), t('property.listView.type'), t('property.listView.grossArea'), t('property.listView.netArea'),
      t('property.listView.doorDirection'), t('property.listView.view'), ...(pricesVisible ? [t('property.listView.price')] : []), t('property.listView.status')];
    const body = list.map((u) => [u.propertyCode, ...(building ? [building(u)] : []), u.floorNo, wingLabel(u.wing),
      u.propertyTypeCode ? typeName(u.propertyTypeCode) : '', roomsLabel(u), grossAreaOf(u), u.netAreaM2, dirLabel(u.direction), u.viewDescription,
      ...(pricesVisible ? [u.priceExVat] : []), resolveStatusMeta(catalog, dimension, u.status).label]);
    downloadText(`${fileName}.csv`, toCsv(header, body));
  };

  const onRowKey = (e: KeyboardEvent<HTMLTableRowElement>, id: number) => {
    if (e.target !== e.currentTarget) return;
    if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onSelect(id); }
  };

  const colLabel: Record<ColKey, string> = {
    building: t('property.listView.building'),
    floor: t('property.floor'),
    wing: t('property.listView.wing'),
    type: t('property.listView.type'),
    grossArea: t('property.listView.grossAreaShort'),
    netArea: t('property.listView.netAreaShort'),
    direction: t('property.listView.doorDirection'),
    view: t('property.listView.view'),
    price: t('property.listView.price'),
    status: t('property.listView.status'),
    actions: t('property.listView.actions'),
  };
  const sortOf: Partial<Record<ColKey, SortKey>> = { building: 'building', floor: 'floor', netArea: 'area', price: 'price', status: 'status' };
  const numericCol = (c: ColKey) => c === 'floor' || c === 'grossArea' || c === 'netArea' || c === 'price';

  const headBg = 'bg-surface-2';
  const th = cx('whitespace-nowrap border-b border-line px-3 py-2 text-left text-caption font-semibold text-ink-muted', headBg);
  const td = 'px-3 py-2 align-middle';
  const stickyCheck = 'sticky left-0 z-[1] w-10 min-w-10 pl-4 pr-1';
  const stickyCode = 'sticky left-10 z-[1] shadow-[inset_-1px_0_0_rgb(var(--line))]';
  const box = 'h-4 w-4 cursor-pointer rounded-sm border-line-strong accent-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus';

  const sortButton = (k: SortKey, label: string, numeric?: boolean) => {
    const active = effectiveSort.key === k;
    const Icon = !active ? ArrowUpDown : effectiveSort.dir === 'asc' ? ArrowUp : ArrowDown;
    return (
      <button type="button" onClick={() => sortBy(k)} title={t('property.listView.sortBy', { column: label })}
        className={cx('group inline-flex items-center gap-1 rounded-sm transition-colors duration-fast hover:text-ink',
          numeric && 'flex-row-reverse', active && 'text-ink', focusRing)}>
        {label}
        <Icon aria-hidden className={cx('h-3.5 w-3.5 shrink-0', active ? 'text-primary' : 'opacity-40 group-hover:opacity-80')} />
      </button>
    );
  };
  const ariaSort = (k: SortKey) => (effectiveSort.key === k ? (effectiveSort.dir === 'asc' ? 'ascending' : 'descending') : 'none') as 'ascending' | 'descending' | 'none';

  const headCell = (c: ColKey, rowSpan?: number) => {
    const k = sortOf[c];
    return (
      <th key={c} scope="col" rowSpan={rowSpan} aria-sort={k ? ariaSort(k) : undefined}
        className={cx(th, numericCol(c) && 'text-right', c === 'actions' && 'w-14 pr-4 text-center', c === 'status' && 'pr-3')}>
        {k ? sortButton(k, colLabel[c], numericCol(c)) : c === 'actions' ? <span className="sr-only">{colLabel[c]}</span> : colLabel[c]}
      </th>
    );
  };

  const muted = (v: ReactNode) => (v === '' || isNil(v) ? <span className="text-ink-subtle">—</span> : v);
  const cols = 2 + visible.length;
  const from = total === 0 ? 0 : (current - 1) * pageSize + 1;
  const to = Math.min(total, current * pageSize);
  const pbtn = cx('inline-flex h-8 min-w-8 items-center justify-center rounded-md px-2 text-[13px] transition-colors duration-fast disabled:opacity-40', focusRing);
  const canCompare = chosen.length >= COMPARE_MIN && chosen.length <= COMPARE_MAX;

  const cell = (c: ColKey, u: InvUnit, active: boolean): ReactNode => {
    switch (c) {
      case 'building': return <td key={c} className={cx(td, 'whitespace-nowrap text-ink')}>{muted(building!(u))}</td>;
      case 'floor': return <td key={c} className={cx(td, 'num text-right text-ink')}>{u.floorNo}</td>;
      case 'wing': return (
        <td key={c} className={td}>
          <span className="inline-flex min-w-6 items-center justify-center rounded-md border border-line bg-surface-2 px-1.5 py-0.5 text-caption font-semibold text-ink-muted">
            {wingLabel(u.wing)}
          </span>
        </td>
      );
      case 'type': {
        const rooms = roomsLabel(u);
        const type = u.propertyTypeCode ? typeName(u.propertyTypeCode) : '';
        return (
          <td key={c} className={cx(td, 'whitespace-nowrap')}>
            {type || rooms ? (
              <div className="leading-tight">
                <div className="font-medium text-ink">{type || rooms}</div>
                {type && rooms && <div className="num text-caption text-ink-subtle">{rooms}</div>}
              </div>
            ) : muted(null)}
          </td>
        );
      }
      case 'grossArea': { const g = grossAreaOf(u); return <td key={c} className={cx(td, 'num text-right text-ink')}>{isNil(g) ? muted(null) : formatNumber(g)}</td>; }
      case 'netArea': return <td key={c} className={cx(td, 'num text-right text-ink')}>{isNil(u.netAreaM2) ? muted(null) : formatNumber(u.netAreaM2)}</td>;
      case 'direction': return <td key={c} className={cx(td, 'whitespace-nowrap text-ink')}>{muted(dirLabel(u.direction))}</td>;
      case 'view': return <td key={c} className={cx(td, 'max-w-[14rem] truncate text-ink-muted')} title={u.viewDescription ?? undefined}>{muted(u.viewDescription)}</td>;
      case 'price': return <td key={c} className={cx(td, 'num whitespace-nowrap text-right font-semibold text-ink')}>{muted(formatPriceShort(u.priceExVat))}</td>;
      case 'status': return <td key={c} className={cx(td, 'pr-3')}><StatusBadge dimension={dimension} code={u.status} /></td>;
      case 'actions': return (
        <td key={c} className={cx(td, 'pr-4 text-center')} onClick={(e) => e.stopPropagation()}>
          <button type="button" onClick={() => onSelect(u.propertyId)} aria-label={t('property.listView.openUnit', { code: u.propertyCode })}
            title={t('property.listView.openUnit', { code: u.propertyCode })}
            className={cx('inline-flex h-7 w-7 items-center justify-center rounded-md text-ink-muted transition-colors duration-fast hover:bg-surface hover:text-ink',
              active && 'text-primary', focusRing)}>
            <MoreHorizontal className="h-4 w-4" aria-hidden />
          </button>
        </td>
      );
    }
  };

  return (
    <section className="flex min-w-0 flex-col overflow-hidden rounded-xl border border-line bg-surface shadow-card">
      <div className="flex flex-wrap items-center gap-2 border-b border-line px-4 py-2.5">
        <span className="num text-[13px] font-medium text-ink">{t('property.listView.unitCount', { count: total })}</span>
        <div className="ml-auto flex items-center gap-2">
          <Popover label={t('property.listView.columnsLabel')} align="end"
            trigger={<Button size="sm" variant="secondary" icon={<Columns3 className="h-3.5 w-3.5" aria-hidden />}>{t('property.listView.columns')}</Button>}>
            <div className="flex flex-col gap-0.5">
              <p className="px-1 pb-1 text-caption font-semibold text-ink-muted">{t('property.listView.columnsLabel')}</p>
              <label className="flex items-center gap-2 rounded-md px-1 py-1 text-[13px] text-ink-muted">
                <input type="checkbox" checked disabled className={box} />
                {t('property.code')}
                <span className="ml-auto text-caption text-ink-subtle">{t('property.listView.alwaysVisible')}</span>
              </label>
              {available.map((c) => (
                <label key={c} className="flex cursor-pointer items-center gap-2 rounded-md px-1 py-1 text-[13px] text-ink hover:bg-surface-2">
                  <input type="checkbox" checked={!hidden.has(c)} onChange={(e) => setColumn(c, e.target.checked)} className={box} />
                  {AREA_COLS.includes(c) ? `${t('property.listView.area')} · ${colLabel[c]}` : colLabel[c]}
                </label>
              ))}
              <div className="mt-1 border-t border-line pt-1.5">
                <Button size="sm" variant="ghost" onClick={resetColumns} disabled={hidden.size === 0}>{t('property.listView.columnsReset')}</Button>
              </div>
            </div>
          </Popover>
          {chosen.length === 0 && (
            <Button size="sm" variant="secondary" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} onClick={() => exportCsv(sorted)}
              disabled={total === 0} title={t('property.listView.exportAll', { count: total })}>
              {t('property.listView.exportExcel')}
            </Button>
          )}
        </div>
      </div>

      <div className="max-h-[calc(100vh-18rem)] min-h-[16rem] overflow-auto scrollbar-thin">
        <table className="w-full min-w-[64rem] border-separate border-spacing-0 text-[13px]">
          <caption className="sr-only">{t('property.listView.caption')} – {t('property.listView.unitCount', { count: total })}</caption>
          <thead className="sticky top-0 z-[2]">
            <tr>
              <th scope="col" rowSpan={grouped ? 2 : undefined} className={cx(th, stickyCheck)}>
                <input type="checkbox" checked={allOnPage} disabled={rows.length === 0}
                  ref={(el) => { if (el) el.indeterminate = pageChecked > 0 && !allOnPage; }}
                  aria-label={t('property.listView.selectPage')} onChange={togglePage} className={box} />
              </th>
              <th scope="col" rowSpan={grouped ? 2 : undefined} aria-sort={ariaSort('code')} className={cx(th, stickyCode)}>
                {sortButton('code', t('property.code'))}
              </th>
              {visible.map((c) => {
                if (!AREA_COLS.includes(c)) return headCell(c, grouped ? 2 : undefined);
                if (c !== areaVisible[0]) return null;
                return (
                  <th key="area" scope="colgroup" colSpan={areaVisible.length} className={cx(th, 'border-l border-r border-line pb-1 text-center')}>
                    {t('property.listView.area')}
                  </th>
                );
              })}
            </tr>
            {grouped && (
              <tr>
                {areaVisible.map((c, i) => {
                  const k = sortOf[c];
                  return (
                    <th key={c} scope="col" aria-sort={k ? ariaSort(k) : undefined}
                      className={cx(th, 'pt-1 text-right font-medium', i === 0 && 'border-l', i === areaVisible.length - 1 && 'border-r')}>
                      {k ? sortButton(k, colLabel[c], true) : colLabel[c]}
                    </th>
                  );
                })}
              </tr>
            )}
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr><td colSpan={cols} className="px-4 py-14 text-center text-ink-muted">{t('property.listView.empty')}</td></tr>
            )}
            {rows.map((u) => {
              const active = u.propertyId === selectedId;
              const isChecked = checkedSet.has(u.propertyId);
              // Opaque cell backgrounds so the sticky columns never show what scrolls under them.
              const bg = active || isChecked ? '[&>td]:bg-primary-soft' : '[&>td]:bg-surface hover:[&>td]:bg-canvas focus-visible:[&>td]:bg-canvas';
              return (
                <tr key={u.propertyId} tabIndex={0} aria-current={active ? 'true' : undefined}
                  data-selected={active || undefined} data-checked={isChecked || undefined}
                  onClick={() => onSelect(u.propertyId)} onKeyDown={(e) => onRowKey(e, u.propertyId)}
                  className={cx('group h-11 cursor-pointer outline-none [&>td]:border-b [&>td]:border-line [&>td]:transition-colors [&>td]:duration-fast',
                    bg,
                    'focus-visible:[&>td:first-child]:shadow-[inset_3px_0_0_rgb(var(--focus))]',
                    active && '[&>td:first-child]:shadow-[inset_3px_0_0_rgb(var(--primary))]')}>
                  <td className={cx(td, stickyCheck)} onClick={(e) => e.stopPropagation()}>
                    <input type="checkbox" checked={isChecked} onChange={() => toggle(u.propertyId)}
                      aria-label={t('property.listView.selectRow', { code: u.propertyCode })} className={box} />
                  </td>
                  <td className={cx(td, stickyCode, 'whitespace-nowrap')}>
                    <span className={cx('num font-semibold tracking-tight', active ? 'text-primary-dark' : 'text-ink')}>{u.propertyCode}</span>
                  </td>
                  {visible.map((c) => cell(c, u, active))}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      {chosen.length > 0 && (
        <div role="toolbar" aria-label={t('property.listView.bulkLabel')}
          className="flex flex-wrap items-center gap-2 border-t border-primary/20 bg-primary-soft px-4 py-2 motion-safe:animate-fade-in">
          <span aria-live="polite" className="num inline-flex items-center gap-1.5 text-[13px] font-semibold text-primary-dark">
            <Check className="h-4 w-4" aria-hidden />
            {t('property.listView.selected', { count: chosen.length })}
          </span>
          <div className="ml-auto flex flex-wrap items-center gap-2">
            {onCompare && (
              <Button size="sm" variant="secondary" icon={<GitCompareArrows className="h-3.5 w-3.5" aria-hidden />} disabled={!canCompare}
                title={t('property.listView.compareHint')} onClick={() => onCompare(chosen.map((u) => u.propertyId))}>
                {t('property.listView.compare')}
              </Button>
            )}
            <Button size="sm" variant="secondary" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} onClick={() => exportCsv(chosen)}
              title={t('property.listView.exportSelected', { count: chosen.length })}>
              {t('property.listView.exportExcel')}
            </Button>
            <Button size="sm" variant="ghost" icon={<X className="h-3.5 w-3.5" aria-hidden />} onClick={() => onChecked([])}>
              {t('property.listView.clearSelection')}
            </Button>
          </div>
        </div>
      )}

      <nav aria-label={t('ds.pagination.label')} className="flex flex-wrap items-center gap-x-4 gap-y-2 border-t border-line px-4 py-2.5">
        <label className="flex items-center gap-1.5 text-caption text-ink-muted">
          {t('property.listView.show')}
          <select value={pageSize} aria-label={t('property.listView.pageSize')}
            onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }}
            className={cx('num h-8 rounded-md border border-line-strong bg-surface px-2 text-caption text-ink', focusRing)}>
            {PAGE_SIZES.map((s) => <option key={s} value={s}>{s}</option>)}
          </select>
          {t('property.listView.perPage')}
        </label>
        <span className="num text-caption text-ink-muted" data-testid="list-range">
          {t('property.listView.range', { from: formatNumber(from), to: formatNumber(to), total: formatNumber(total) })}
        </span>
        <div className="ml-auto flex items-center gap-0.5">
          <button type="button" className={cx(pbtn, 'text-ink-muted hover:bg-surface-2')} disabled={current <= 1}
            onClick={() => setPage(current - 1)} aria-label={t('ds.pagination.prev')}>
            <ChevronLeft className="h-4 w-4" aria-hidden />
          </button>
          {pageList(current, pages).map((p, i) =>
            p === 'gap' ? <span key={`g${i}`} aria-hidden className="px-1 text-ink-subtle">…</span> : (
              <button key={p} type="button" onClick={() => setPage(p)} aria-current={p === current ? 'page' : undefined}
                aria-label={t('ds.pagination.page', { page: p })}
                className={cx(pbtn, 'num', p === current ? 'bg-primary font-semibold text-on-primary shadow-card' : 'text-ink hover:bg-surface-2')}>
                {p}
              </button>
            ))}
          <button type="button" className={cx(pbtn, 'text-ink-muted hover:bg-surface-2')} disabled={current >= pages}
            onClick={() => setPage(current + 1)} aria-label={t('ds.pagination.next')}>
            <ChevronRight className="h-4 w-4" aria-hidden />
          </button>
        </div>
      </nav>
    </section>
  );
}
